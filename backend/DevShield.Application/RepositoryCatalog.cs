using DevShield.Domain;

namespace DevShield.Application;

public sealed record RepositorySummary(Guid Id, string FullName, string DefaultBranch, RepositoryStatus Status);

public sealed record AnalysisRunSummary(Guid Id, Guid RepositoryId, string HeadSha, AnalysisStatus Status);

public sealed record Page<T>(IReadOnlyList<T> Items, Guid? NextCursor);

public interface IRepositoryCatalog
{
    Task<RepositorySummary?> FindVisibleAsync(Guid userId, Guid workspaceId, Guid repositoryId,
        CancellationToken cancellationToken);
    Task<IReadOnlyList<RepositorySummary>> ListVisibleAsync(
        Guid userId, Guid workspaceId, Guid? after, int limit, CancellationToken cancellationToken);

    Task<AnalysisRunSummary?> FindVisibleRunAsync(
        Guid userId, Guid workspaceId, Guid repositoryId, Guid runId, CancellationToken cancellationToken);
}

public interface IRepositoryCatalogService
{
    Task<RepositorySummary?> FindAsync(Guid userId, Guid workspaceId, Guid repositoryId,
        CancellationToken cancellationToken);
    Task<Page<RepositorySummary>> ListAsync(
        Guid userId, Guid workspaceId, Guid? after, int pageSize, CancellationToken cancellationToken);

    Task<AnalysisRunSummary?> FindRunAsync(
        Guid userId, Guid workspaceId, Guid repositoryId, Guid runId, CancellationToken cancellationToken);
}

public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

public sealed class RepositoryCatalogService(IRepositoryCatalog catalog) : IRepositoryCatalogService
{
    public const int MaxPageSize = 100;

    public Task<RepositorySummary?> FindAsync(Guid userId, Guid workspaceId, Guid repositoryId,
        CancellationToken cancellationToken) =>
        catalog.FindVisibleAsync(userId, workspaceId, repositoryId, cancellationToken);

    public async Task<Page<RepositorySummary>> ListAsync(
        Guid userId, Guid workspaceId, Guid? after, int pageSize, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pageSize, MaxPageSize);

        var rows = await catalog.ListVisibleAsync(userId, workspaceId, after, pageSize + 1, cancellationToken);
        var items = rows.Take(pageSize).ToArray();
        return new Page<RepositorySummary>(items, rows.Count > pageSize ? items[^1].Id : null);
    }

    public Task<AnalysisRunSummary?> FindRunAsync(
        Guid userId, Guid workspaceId, Guid repositoryId, Guid runId, CancellationToken cancellationToken) =>
        catalog.FindVisibleRunAsync(userId, workspaceId, repositoryId, runId, cancellationToken);
}
