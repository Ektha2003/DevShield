using System.Text.Json;
using DevShield.Application;
using DevShield.Domain;
using DevShield.Infrastructure.IntentLock;
using DevShield.Infrastructure.Pipeline;
using Microsoft.EntityFrameworkCore;

namespace DevShield.Infrastructure.GitHub;

public sealed class GitHubWebhookProcessor(ApplicationDbContext database, InstallationService installations,
    IGitHubGateway github, IntentRunQueue intentQueue, PipelineQueue pipeline, TimeProvider time)
{
    public const int MaxAttempts = 12;

    public async Task ProcessAsync(Guid id, CancellationToken cancellationToken)
    {
        var pending = await database.WebhookDeliveries.AsNoTracking().Where(item => item.Id == id)
            .Select(item => item.EventMetadataJson).SingleOrDefaultAsync(cancellationToken);
        if (pending is null)
        {
            return;
        }

        var notice = JsonSerializer.Deserialize<WebhookNotice>(pending)!;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await IntegrationLocks.LockAsync(database, InstallationService.Key(notice.InstallationId), cancellationToken);
        var delivery = await database.WebhookDeliveries.SingleAsync(item => item.Id == id, cancellationToken);
        if (delivery.ProcessedAtUtc is not null || delivery.Attempts >= MaxAttempts ||
            delivery.NextAttemptAtUtc > time.GetUtcNow())
        {
            return;
        }

        var installation = await database.GitHubInstallations.SingleAsync(item => item.Id == delivery.GitHubInstallationId &&
            item.WorkspaceId == delivery.WorkspaceId && item.GitHubInstallationId == notice.InstallationId,
            cancellationToken);
        if (delivery.EventType is "installation" or "installation_repositories")
        {
            await installations.SynchronizeAsync(installation, cancellationToken);
        }
        else if (installation.SuspendedAtUtc is null && delivery.RepositoryId is Guid repoId)
        {
            var repo = await database.Repositories.SingleOrDefaultAsync(item => item.Id == repoId &&
                item.WorkspaceId == delivery.WorkspaceId && item.GitHubInstallationId == installation.Id, cancellationToken);
            if (repo is { Status: RepositoryStatus.Connected })
            {
                if (delivery.EventType == "repository_backfill" && notice.RequestedBy is Guid user &&
                    await CanSyncAsync(user, repo.WorkspaceId, repo.Id, cancellationToken))
                {
                    await ImportOpenAsync(repo, installation.GitHubInstallationId, cancellationToken);
                }
                else if (delivery.EventType == "push")
                {
                    await ImportOpenAsync(repo, installation.GitHubInstallationId, cancellationToken);
                }
                else if (delivery.EventType == "pull_request" && notice.PullNumber is int number)
                {
                    await ProjectPullAsync(installation, repo, number, cancellationToken);
                }
                else if (delivery.EventType == "workflow_run" && notice.Workflow is { } workflow)
                {
                    await IntegrationLocks.LockAsync(database, IntentRunQueue.Key(repo.Id), cancellationToken);
                    await ProjectWorkflowAsync(repo, workflow, cancellationToken);
                    await database.SaveChangesAsync(cancellationToken);
                    if (workflow.Status is "completed" or "queued" or "requested" or "in_progress" or "waiting" or "pending")
                    {
                        var pulls = await database.PullRequests.Where(item => item.WorkspaceId == repo.WorkspaceId &&
                            item.RepositoryId == repo.Id && item.HeadSha == workflow.HeadSha && item.ClosedAtUtc == null)
                            .OrderByDescending(item => item.UpdatedAtUtc).Take(20).ToListAsync(cancellationToken);
                        foreach (var pull in pulls)
                        {
                            await pipeline.EnqueueLockedAsync(pull, cancellationToken);
                        }
                    }
                }
            }
        }

        delivery.ProcessedAtUtc = time.GetUtcNow();
        delivery.FailureCode = null;
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<bool> SyncOpenAsync(Guid user, Guid workspace, Guid id,
        CancellationToken token)
    {
        if (!await CanSyncAsync(user, workspace, id, token)) return false;
        var query = from repo in database.Repositories
                    join app in database.GitHubInstallations on repo.GitHubInstallationId equals app.Id
                    where repo.Id == id && repo.WorkspaceId == workspace && app.WorkspaceId == workspace &&
                        app.SuspendedAtUtc == null && repo.Status == RepositoryStatus.Connected
                    select new { Repo = repo, Installation = app.GitHubInstallationId };
        var candidate = await query.AsNoTracking().SingleOrDefaultAsync(token);
        if (candidate is null) return false;
        // Read GitHub before taking the transaction and advisory locks, so slow or paged responses
        // do not block webhook, analysis and policy work for this installation.
        var fetchedAt = time.GetUtcNow();
        var rows = await github.OpenPullsAsync(candidate.Installation, candidate.Repo.GitHubRepositoryId, token);
        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await IntegrationLocks.LockAsync(database, InstallationService.Key(candidate.Installation), token);
        var current = await query.SingleOrDefaultAsync(token);
        if (current is null || current.Installation != candidate.Installation ||
            !await CanSyncAsync(user, workspace, id, token)) return false;
        await ApplyOpenAsync(current.Repo, rows, fetchedAt, token);
        await transaction.CommitAsync(token);
        return true;
    }

    private Task<bool> CanSyncAsync(Guid user, Guid workspace, Guid repository, CancellationToken token) =>
        (from repo in new RepositoryCatalog(database).VisibleRepositories(user, workspace)
         from member in database.WorkspaceMembers
         where repo.Id == repository && member.WorkspaceId == workspace && member.UserId == user &&
             (member.Role == WorkspaceRole.Owner || member.Role == WorkspaceRole.Reviewer)
         select repo.Id).AnyAsync(token);

    private async Task ImportOpenAsync(Repository repo, long installation, CancellationToken token)
    {
        await IntegrationLocks.LockAsync(database, IntentRunQueue.Key(repo.Id), token);
        var fetchedAt = time.GetUtcNow();
        var rows = await github.OpenPullsAsync(installation, repo.GitHubRepositoryId, token);
        await ApplyOpenAsync(repo, rows, fetchedAt, token);
    }

    private async Task ApplyOpenAsync(Repository repo, IReadOnlyList<GitHubPullInfo> rows, DateTimeOffset fetchedAt,
        CancellationToken token)
    {
        await IntegrationLocks.LockAsync(database, IntentRunQueue.Key(repo.Id), token);
        foreach (var row in rows)
        {
            await ApplyPullAsync(repo, row, token, fetchedAt);
            await database.SaveChangesAsync(token);
        }

        // The gateway returns every open pull request or fails, so a tracked pull request missing from the list
        // was closed or merged while its webhook was missed. Rows changed after the list was read are left to
        // their own webhook projection.
        var open = rows.Select(row => row.Number).ToHashSet();
        var tracked = await database.PullRequests.Where(item => item.WorkspaceId == repo.WorkspaceId &&
            item.RepositoryId == repo.Id && item.ClosedAtUtc == null && item.UpdatedAtUtc <= fetchedAt)
            .ToListAsync(token);
        foreach (var pull in tracked.Where(item => !open.Contains(item.Number)))
        {
            await CloseAsync(pull, token);
        }

        await database.SaveChangesAsync(token);
    }

    private async Task ProjectPullAsync(GitHubInstallation installation, Repository repository, int number,
        CancellationToken cancellationToken)
    {
        await IntegrationLocks.LockAsync(database, IntentRunQueue.Key(repository.Id), cancellationToken);
        var remote = await github.PullAsync(installation.GitHubInstallationId, repository.FullName, number, cancellationToken);
        await ApplyPullAsync(repository, remote, cancellationToken);
    }

    private async Task ApplyPullAsync(Repository repository, GitHubPullInfo remote, CancellationToken cancellationToken,
        DateTimeOffset? observedAt = null)
    {
        var number = remote.Number;
        var pull = await database.PullRequests.SingleOrDefaultAsync(item => item.WorkspaceId == repository.WorkspaceId &&
            item.RepositoryId == repository.Id && item.Number == number, cancellationToken);
        if (observedAt is DateTimeOffset read && pull is not null && pull.UpdatedAtUtc > read)
        {
            // A webhook projected a newer state after this list was read from GitHub.
            return;
        }

        if (remote.HeadRepositoryId != repository.GitHubRepositoryId || remote.State != "open" || remote.Draft)
        {
            if (pull is not null)
            {
                await CloseAsync(pull, cancellationToken);
            }

            return;
        }
        if (pull is null)
        {
            pull = new PullRequest
            {
                WorkspaceId = repository.WorkspaceId, RepositoryId = repository.Id, Number = number,
                Title = remote.Title, BaseSha = remote.BaseSha, HeadSha = remote.HeadSha
            };
            database.PullRequests.Add(pull);
        }

        pull.Title = remote.Title;
        pull.BaseSha = remote.BaseSha;
        pull.HeadSha = remote.HeadSha;
        pull.BaseBranch = remote.BaseBranch;
        pull.ClosedAtUtc = null;
        await pipeline.EnqueueLockedAsync(pull, cancellationToken);
    }

    private async Task CloseAsync(PullRequest pull, CancellationToken cancellationToken)
    {
        pull.ClosedAtUtc = time.GetUtcNow();
        await intentQueue.InvalidateLockedAsync(pull, cancellationToken);
        await pipeline.InvalidateLockedAsync(pull, cancellationToken);
    }

    private async Task ProjectWorkflowAsync(Repository repository, WebhookWorkflow workflow,
        CancellationToken cancellationToken)
    {
        var rows = database.Set<WorkflowRunObservation>();
        var observation = await rows.SingleOrDefaultAsync(item => item.RepositoryId == repository.Id &&
            item.ProviderRunId == workflow.RunId && item.Attempt == workflow.Attempt, cancellationToken);
        if (observation is null)
        {
            observation = new WorkflowRunObservation
            {
                WorkspaceId = repository.WorkspaceId, RepositoryId = repository.Id, ProviderRunId = workflow.RunId,
                Attempt = workflow.Attempt, HeadSha = workflow.HeadSha, Status = workflow.Status
            };
            rows.Add(observation);
        }
        else if (observation.HeadSha != workflow.HeadSha || observation.ProviderUpdatedAtUtc > workflow.UpdatedAtUtc ||
            (observation.Status == "completed" && workflow.Status != "completed"))
        {
            return;
        }

        observation.WorkflowId = workflow.WorkflowId;
        observation.Status = workflow.Status;
        observation.Conclusion = workflow.Conclusion;
        observation.ProviderUpdatedAtUtc = workflow.UpdatedAtUtc.ToUniversalTime();
    }
}
