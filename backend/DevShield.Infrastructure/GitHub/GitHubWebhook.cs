using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DevShield.Application;
using DevShield.Domain;
using Microsoft.EntityFrameworkCore;

namespace DevShield.Infrastructure.GitHub;

public static class GitHubWebhook
{
    public static bool CheckSignature(ReadOnlySpan<byte> body, string? signature, string secret)
    {
        if (string.IsNullOrEmpty(secret) || signature is not { Length: 71 } ||
            !signature.StartsWith("sha256=", StringComparison.Ordinal))
        {
            return false;
        }

        byte[] actual;
        try
        {
            actual = Convert.FromHexString(signature.AsSpan(7));
        }
        catch (FormatException)
        {
            return false;
        }

        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    public static WebhookNotice? Read(string eventType, byte[] bytes)
    {
        if (eventType is not ("installation" or "installation_repositories" or "pull_request" or "workflow_run" or "push"))
        {
            return null;
        }

        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 32 });
        var root = document.RootElement;
        if (!root.TryGetProperty("installation", out var installation) ||
            !installation.TryGetProperty("id", out var providerId) || !providerId.TryGetInt64(out var id) || id <= 0)
        {
            throw new JsonException();
        }

        var action = eventType == "push" ? "push" : root.GetProperty("action").GetString() ?? "";
        if (action.Length > 24)
        {
            throw new JsonException();
        }

        if (eventType == "installation")
        {
            return action is "created" or "deleted" or "suspend" or "unsuspend" or "new_permissions_accepted"
                ? new WebhookNotice(id, action) : null;
        }

        if (eventType == "installation_repositories")
        {
            if (action is not ("added" or "removed"))
            {
                return null;
            }

            var removed = root.GetProperty("repositories_removed").EnumerateArray()
                .Select(item => item.GetProperty("id").GetInt64()).Distinct().ToArray();
            return new WebhookNotice(id, action, RemovedRepositoryIds: removed);
        }

        if (eventType == "pull_request" && action is not ("opened" or "reopened" or "synchronize" or
            "ready_for_review" or "converted_to_draft" or "edited" or "closed"))
        {
            return null;
        }

        if (eventType == "workflow_run" && action is not ("requested" or "in_progress" or "completed"))
        {
            return null;
        }

        var repository = root.GetProperty("repository").GetProperty("id").GetInt64();
        if (repository <= 0)
        {
            throw new JsonException();
        }

        if (eventType == "push")
        {
            return root.GetProperty("ref").GetString()?.StartsWith("refs/heads/", StringComparison.Ordinal) == true
                ? new WebhookNotice(id, action, repository) : null;
        }

        if (eventType == "pull_request")
        {
            var number = root.GetProperty("number").GetInt32();
            return number > 0 ? new WebhookNotice(id, action, repository, number) : throw new JsonException();
        }

        var run = root.GetProperty("workflow_run");
        var observation = new WebhookWorkflow(run.GetProperty("id").GetInt64(),
            run.GetProperty("workflow_id").GetInt64(), run.GetProperty("run_attempt").GetInt32(),
            run.GetProperty("head_sha").GetString() ?? "", run.GetProperty("status").GetString() ?? "",
            run.GetProperty("conclusion").GetString(), run.GetProperty("updated_at").GetDateTimeOffset());
        if (observation is not { RunId: > 0, WorkflowId: > 0, Attempt: > 0, HeadSha.Length: > 0 and <= 64,
            Status.Length: > 0 and <= 24, Conclusion: null or { Length: <= 30 } })
        {
            throw new JsonException();
        }

        return new WebhookNotice(id, action, repository, Workflow: observation);
    }
}

public sealed record WebhookNotice(long InstallationId, string Action, long? RepositoryId = null,
    int? PullNumber = null, long[]? RemovedRepositoryIds = null, WebhookWorkflow? Workflow = null, Guid? RequestedBy = null);

public sealed record WebhookWorkflow(long RunId, long WorkflowId, int Attempt, string HeadSha, string Status,
    string? Conclusion, DateTimeOffset UpdatedAtUtc);

public sealed class GitHubWebhookInbox(ApplicationDbContext database, IGitHubGateway github, TimeProvider time)
{
    public async Task AcceptAsync(Guid deliveryId, string eventType, WebhookNotice notice,
        CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await IntegrationLocks.LockAsync(database, $"delivery:{deliveryId}", cancellationToken);
        var id = deliveryId.ToString("D");
        if (await database.WebhookDeliveries.AnyAsync(item => item.DeliveryId == id, cancellationToken))
        {
            return;
        }

        var requiresImmediateRevocation =
            (eventType == "installation" && notice.Action is "deleted" or "suspend") ||
            (eventType == "installation_repositories" && notice.RemovedRepositoryIds is { Length: > 0 });
        var revokeNow = requiresImmediateRevocation && await IntegrationLocks.TryLockAsync(
            database, InstallationService.Key(notice.InstallationId), cancellationToken);
        var installation = await database.GitHubInstallations.SingleOrDefaultAsync(
            item => item.GitHubInstallationId == notice.InstallationId, cancellationToken);
        if (installation is null)
        {
            return;
        }

        var connected = database.Repositories.Where(item => item.WorkspaceId == installation.WorkspaceId &&
            item.GitHubInstallationId == installation.Id);
        Guid? repositoryId = null;
        if (notice.RepositoryId is long remoteRepoId)
        {
            repositoryId = await connected.Where(item => item.GitHubRepositoryId == remoteRepoId)
                .Select(item => (Guid?)item.Id).SingleOrDefaultAsync(cancellationToken);
            if (repositoryId is null)
            {
                return;
            }
        }

        if (revokeNow && eventType == "installation" && notice.Action is "deleted" or "suspend")
        {
            installation.SuspendedAtUtc = time.GetUtcNow();
            github.Invalidate(notice.InstallationId);
        }

        if (revokeNow && eventType == "installation" && notice.Action == "deleted")
        {
            foreach (var repository in await connected.ToListAsync(cancellationToken))
            {
                repository.Status = RepositoryStatus.Disconnected;
            }
        }
        else if (revokeNow && eventType == "installation_repositories" && notice.RemovedRepositoryIds is { Length: > 0 } removed)
        {
            github.Invalidate(notice.InstallationId);
            foreach (var repository in await connected.Where(item => removed.Contains(item.GitHubRepositoryId))
                .ToListAsync(cancellationToken))
            {
                repository.Status = RepositoryStatus.Disconnected;
            }
        }

        database.WebhookDeliveries.Add(new WebhookDelivery
        {
            WorkspaceId = installation.WorkspaceId, GitHubInstallationId = installation.Id, RepositoryId = repositoryId,
            DeliveryId = id, EventType = eventType, EventMetadataJson = JsonSerializer.Serialize(notice),
            ProcessedAtUtc = revokeNow && eventType == "installation" && notice.Action is "deleted" or "suspend"
                ? time.GetUtcNow() : null
        });
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
