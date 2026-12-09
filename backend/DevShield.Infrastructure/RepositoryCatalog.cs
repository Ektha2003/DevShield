using DevShield.Application;
using DevShield.Domain;
using Microsoft.EntityFrameworkCore;

namespace DevShield.Infrastructure;

internal sealed class RepositoryCatalog(ApplicationDbContext database) : IRepositoryCatalog
{
    public Task<RepositorySummary?> FindVisibleAsync(Guid userId, Guid workspaceId, Guid repositoryId,
        CancellationToken cancellationToken) => VisibleRepositories(userId, workspaceId)
        .Where(repository => repository.Id == repositoryId).Select(repository => new RepositorySummary(
            repository.Id, repository.FullName, repository.DefaultBranch, repository.Status))
        .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<RepositorySummary>> ListVisibleAsync(
        Guid userId, Guid workspaceId, Guid? after, int limit, CancellationToken cancellationToken)
    {
        var query = VisibleRepositories(userId, workspaceId);
        if (after is Guid cursor)
        {
            query = query.Where(repository => repository.Id.CompareTo(cursor) > 0);
        }

        return await query.OrderBy(repository => repository.Id).Take(limit)
            .Select(repository => new RepositorySummary(
                repository.Id, repository.FullName, repository.DefaultBranch, repository.Status))
            .ToListAsync(cancellationToken);
    }

    public Task<AnalysisRunSummary?> FindVisibleRunAsync(
        Guid userId, Guid workspaceId, Guid repositoryId, Guid runId, CancellationToken cancellationToken) =>
        (from run in database.AnalysisRuns.AsNoTracking()
         join repository in VisibleRepositories(userId, workspaceId) on run.RepositoryId equals repository.Id
         where run.WorkspaceId == workspaceId && run.RepositoryId == repositoryId && run.Id == runId
         select new AnalysisRunSummary(run.Id, repository.Id, run.HeadSha, run.Status))
        .SingleOrDefaultAsync(cancellationToken);

    internal IQueryable<Repository> VisibleRepositories(Guid userId, Guid workspaceId) =>
        database.Repositories.AsNoTracking().Where(repository =>
            repository.WorkspaceId == workspaceId &&
            repository.Status == RepositoryStatus.Connected &&
            database.GitHubInstallations.Any(installation =>
                installation.WorkspaceId == workspaceId &&
                installation.Id == repository.GitHubInstallationId &&
                installation.SuspendedAtUtc == null) &&
            database.WorkspaceMembers.Any(member =>
                member.WorkspaceId == workspaceId && member.UserId == userId &&
                (member.Role == WorkspaceRole.Owner || database.RepositoryGrants.Any(grant =>
                    grant.WorkspaceId == workspaceId && grant.RepositoryId == repository.Id &&
                    grant.UserId == userId))));
}
