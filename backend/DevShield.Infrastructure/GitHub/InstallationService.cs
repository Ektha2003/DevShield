using System.Text.Json;
using DevShield.Application;
using DevShield.Domain;
using Microsoft.EntityFrameworkCore;

namespace DevShield.Infrastructure.GitHub;

public sealed record InstallationSummary(Guid Id, long GitHubId, string AccountLogin, bool Suspended);
public sealed record ConnectRepositoryRequest(Guid WorkspaceId, Guid InstallationId, long GitHubRepositoryId);

public sealed class RepositoryConnectionException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

public sealed class InstallationService(ApplicationDbContext database, IGitHubGateway github, TimeProvider time)
{
    public Task<bool> IsOwnerAsync(Guid user, Guid workspace, CancellationToken cancellationToken) =>
        database.WorkspaceMembers.AnyAsync(member => member.WorkspaceId == workspace && member.UserId == user &&
            member.Role == WorkspaceRole.Owner, cancellationToken);

    public Task<bool> IsIdentityAsync(Guid userId, long gitHubId, CancellationToken token) =>
        database.Users.AnyAsync(user => user.Id == userId && user.GitHubUserId == gitHubId, token);

    public async Task<bool> BindInstallationAsync(Guid userId, Guid workspace, long installationNumber,
        GitHubIdentity identity, string userToken, CancellationToken cancellationToken)
    {
        if (!await IsOwnerAsync(userId, workspace, cancellationToken) ||
            !await database.Users.AnyAsync(user => user.Id == userId && user.GitHubUserId == identity.Id, cancellationToken))
        {
            return false;
        }

        var installation = await github.InstallationAsync(installationNumber, cancellationToken);
        if (installation is null || installation.SuspendedAt is not null ||
            !await github.CanAdministerAsync(userToken, identity, installation, cancellationToken))
        {
            return false;
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await IntegrationLocks.LockAsync(database, Key(installationNumber), cancellationToken);
        var current = await database.GitHubInstallations.SingleOrDefaultAsync(
            item => item.GitHubInstallationId == installationNumber, cancellationToken);
        if (current is not null && (current.WorkspaceId != workspace || current.GitHubAccountId != installation.AccountId))
        {
            return false;
        }

        var verified = await github.InstallationAsync(installationNumber, cancellationToken);
        if (verified is null || verified.AccountId != installation.AccountId || verified.SuspendedAt is not null ||
            !await IsOwnerAsync(userId, workspace, cancellationToken))
        {
            return false;
        }

        if (current is null)
        {
            database.GitHubInstallations.Add(new GitHubInstallation
            {
                WorkspaceId = workspace, GitHubInstallationId = verified.Id,
                GitHubAccountId = verified.AccountId, AccountLogin = verified.Login
            });
        }
        else
        {
            current.SuspendedAtUtc = null;
        }

        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<IReadOnlyList<InstallationSummary>> ListAsync(Guid workspace, CancellationToken cancellationToken) =>
        await database.GitHubInstallations.AsNoTracking().Where(item => item.WorkspaceId == workspace)
            .OrderBy(item => item.SuspendedAtUtc != null).ThenBy(item => item.AccountLogin).ThenBy(item => item.Id).Select(item => new InstallationSummary(item.Id,
                item.GitHubInstallationId, item.AccountLogin, item.SuspendedAtUtc != null)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<GitHubRepositoryInfo>?> ListRepositoriesAsync(
        Guid workspace, Guid installationId, CancellationToken cancellationToken)
    {
        var installation = await database.GitHubInstallations.AsNoTracking().SingleOrDefaultAsync(
            item => item.Id == installationId && item.WorkspaceId == workspace, cancellationToken);
        if (installation is null || installation.SuspendedAtUtc is not null)
        {
            return null;
        }

        var live = await github.InstallationAsync(installation.GitHubInstallationId, cancellationToken);
        return IsLive(installation, live)
            ? await github.RepositoriesAsync(installation.GitHubInstallationId, cancellationToken) : null;
    }

    public async Task<RepositorySummary?> ConnectAsync(Guid user, ConnectRepositoryRequest request,
        CancellationToken cancellationToken)
    {
        var candidate = await database.GitHubInstallations.AsNoTracking().SingleOrDefaultAsync(item =>
            item.Id == request.InstallationId && item.WorkspaceId == request.WorkspaceId, cancellationToken);
        if (candidate is null)
        {
            return null;
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await IntegrationLocks.LockAsync(database, Key(candidate.GitHubInstallationId), cancellationToken);
        var installation = await database.GitHubInstallations.SingleAsync(item => item.Id == candidate.Id, cancellationToken);
        if (!await IsOwnerAsync(user, request.WorkspaceId, cancellationToken))
            throw new RepositoryConnectionException(403, "Only a workspace owner can connect a repository.");
        if (installation.SuspendedAtUtc is not null)
        {
            throw new RepositoryConnectionException(409, "This installation is suspended.");
        }

        var live = await github.InstallationAsync(installation.GitHubInstallationId, cancellationToken);
        if (!IsLive(installation, live))
        {
            throw new RepositoryConnectionException(409, "GitHub installation access has been revoked or suspended.");
        }

        var repositories = await github.RepositoriesAsync(installation.GitHubInstallationId, cancellationToken);
        var remote = repositories.SingleOrDefault(item => item.Id == request.GitHubRepositoryId);
        if (remote is null)
        {
            throw new RepositoryConnectionException(400, "This repository is outside the selected installation.");
        }

        await IntegrationLocks.LockAsync(database, $"connect:{request.WorkspaceId}:{remote.Id}", cancellationToken);
        var existing = await database.Repositories.SingleOrDefaultAsync(item => item.WorkspaceId == request.WorkspaceId &&
            item.GitHubRepositoryId == request.GitHubRepositoryId, cancellationToken);
        var needsImport = existing is null || existing.Status != RepositoryStatus.Connected ||
            existing.GitHubInstallationId != installation.Id;
        if (existing is not null && existing.GitHubInstallationId != installation.Id)
        {
            var previous = await database.GitHubInstallations.SingleAsync(item =>
                item.WorkspaceId == request.WorkspaceId && item.Id == existing.GitHubInstallationId, cancellationToken);
            if (previous.SuspendedAtUtc is null && IsLive(previous,
                await github.InstallationAsync(previous.GitHubInstallationId, cancellationToken)))
                throw new RepositoryConnectionException(409, "This repository is connected through another active installation.");
            existing.GitHubInstallationId = installation.Id;
        }

        var repository = existing ?? new Repository
        {
            WorkspaceId = request.WorkspaceId, GitHubInstallationId = installation.Id,
            GitHubRepositoryId = remote.Id, FullName = remote.FullName, DefaultBranch = remote.DefaultBranch
        };
        if (existing is null)
        {
            database.Repositories.Add(repository);
        }

        repository.FullName = remote.FullName;
        repository.DefaultBranch = remote.DefaultBranch;
        repository.Status = RepositoryStatus.Connected;
        if (needsImport)
        {
            database.WebhookDeliveries.Add(new WebhookDelivery
            {
                WorkspaceId = request.WorkspaceId, GitHubInstallationId = installation.Id, RepositoryId = repository.Id,
                DeliveryId = Guid.NewGuid().ToString("D"), EventType = "repository_backfill",
                EventMetadataJson = JsonSerializer.Serialize(new WebhookNotice(installation.GitHubInstallationId,
                    "connect", remote.Id, RequestedBy: user))
            });
        }
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Summarize(repository);
    }

    public async Task<RepositorySummary?> ChangeAsync(Guid user, Guid workspace, Guid repositoryId,
        bool disconnect, CancellationToken cancellationToken)
    {
        var candidate = await (from repository in database.Repositories.AsNoTracking()
            join installation in database.GitHubInstallations on repository.GitHubInstallationId equals installation.Id
            where repository.WorkspaceId == workspace && repository.Id == repositoryId
            select new { installation.GitHubInstallationId, InstallationId = installation.Id })
            .SingleOrDefaultAsync(cancellationToken);
        if (candidate is null)
        {
            return null;
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await IntegrationLocks.LockAsync(database, Key(candidate.GitHubInstallationId), cancellationToken);
        if (!await IsOwnerAsync(user, workspace, cancellationToken))
        {
            return null;
        }

        var current = await database.Repositories.SingleAsync(item => item.Id == repositoryId &&
            item.WorkspaceId == workspace, cancellationToken);
        if (disconnect)
        {
            current.Status = RepositoryStatus.Disconnected;
        }
        else
        {
            var installation = await database.GitHubInstallations.SingleAsync(
                item => item.Id == candidate.InstallationId, cancellationToken);
            await SynchronizeAsync(installation, cancellationToken);
        }

        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Summarize(current);
    }

    internal async Task SynchronizeAsync(GitHubInstallation installation, CancellationToken cancellationToken)
    {
        var live = await github.InstallationAsync(installation.GitHubInstallationId, cancellationToken);
        var repositories = await database.Repositories.Where(item => item.WorkspaceId == installation.WorkspaceId &&
            item.GitHubInstallationId == installation.Id).ToListAsync(cancellationToken);
        if (!IsLive(installation, live))
        {
            installation.SuspendedAtUtc = live?.SuspendedAt ?? time.GetUtcNow();
            github.Invalidate(installation.GitHubInstallationId);
            if (live is null)
            {
                foreach (var repository in repositories)
                {
                    repository.Status = RepositoryStatus.Disconnected;
                }
            }

            return;
        }

        var available = (await github.RepositoriesAsync(installation.GitHubInstallationId, cancellationToken))
            .ToDictionary(item => item.Id);
        installation.SuspendedAtUtc = null;
        foreach (var repository in repositories)
        {
            if (available.TryGetValue(repository.GitHubRepositoryId, out var remote))
            {
                repository.FullName = remote.FullName;
                repository.DefaultBranch = remote.DefaultBranch;
            }
            else
            {
                repository.Status = RepositoryStatus.Disconnected;
            }
        }
    }

    private static bool IsLive(GitHubInstallation local, GitHubInstallationInfo? remote) =>
        remote is not null && remote.AccountId == local.GitHubAccountId && remote.SuspendedAt is null;

    private static RepositorySummary Summarize(Repository item) =>
        new(item.Id, item.FullName, item.DefaultBranch, item.Status);

    internal static string Key(long providerInstallationId) => $"installation:{providerInstallationId}";
}
