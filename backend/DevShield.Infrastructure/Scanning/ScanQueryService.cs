using System.Linq.Expressions;
using DevShield.Application;
using DevShield.Application.Scanning;
using DevShield.Domain;
using Microsoft.EntityFrameworkCore;

namespace DevShield.Infrastructure.Scanning;

public sealed class ScanQueryService(ApplicationDbContext database)
{
    public Task<Page<ScanSummary>> ListAsync(Guid workspace, Guid repository, Guid? cursor, int pageSize,
        CancellationToken token) => PageAsync(Owned(workspace, repository), cursor, pageSize,
            item => new ScanSummary(item.Id, item.CommitSha, item.DefaultBranch, item.Status, item.CreatedAtUtc,
                item.StartedAtUtc, item.FinishedAtUtc, item.Progress, item.CoverageJson),
            item => item.Id, descending: true, token);

    public async Task<ScanSummary?> FindAsync(Guid workspace, Guid repository, Guid scanId, CancellationToken token)
    {
        var scan = await Owned(workspace, repository).SingleOrDefaultAsync(item => item.Id == scanId, token);
        return scan is null ? null : Summarize(scan);
    }

    public Task<Guid?> ResolveAsync(Guid workspace, Guid repository, Guid? scan, CancellationToken token)
    {
        var query = Owned(workspace, repository);
        query = scan is Guid id ? query.Where(item => item.Id == id) :
            query.Where(item => item.Status == ScanStatus.Completed || item.Status == ScanStatus.Partial);
        return query.OrderByDescending(item => item.CreatedAtUtc).ThenByDescending(item => item.Id)
            .Select(item => (Guid?)item.Id).FirstOrDefaultAsync(token);
    }

    public Task<Page<ScanFileSummary>> FilesAsync(Guid workspace, Guid repository, Guid scan, Guid? cursor,
        int size, CancellationToken token) => PageAsync(database.RepositoryScanFiles.AsNoTracking().Where(item =>
            item.RepositoryScanId == scan && item.WorkspaceId == workspace && item.RepositoryId == repository),
            cursor, size, item => new ScanFileSummary(item.Id, item.Path, item.Kind, item.ByteCount, item.BlobSha),
            item => item.Id, descending: false, token);

    public Task<Page<ScanSymbolSummary>> SymbolsAsync(Guid workspace, Guid repository, Guid scan, Guid? cursor,
        int size, CancellationToken token) => PageAsync(database.CodeSymbols.AsNoTracking().Where(item =>
            item.RepositoryScanId == scan && item.WorkspaceId == workspace && item.RepositoryId == repository),
            cursor, size, item => new ScanSymbolSummary(item.Id, item.Path, item.Kind, item.Name, item.StartLine, item.EvidenceKind),
            item => item.Id, descending: false, token);

    public Task<Page<ScanEndpointSummary>> EndpointsAsync(Guid workspace, Guid repository, Guid scan, Guid? cursor,
        int size, CancellationToken token) => PageAsync(database.RepositoryScanEndpoints.AsNoTracking().Where(item =>
            item.RepositoryScanId == scan && item.WorkspaceId == workspace && item.RepositoryId == repository),
            cursor, size, item => new ScanEndpointSummary(item.Id, item.Path, item.Route, item.Method, item.EvidenceKind),
            item => item.Id, descending: false, token);

    public async Task<ScanGraph?> GraphAsync(Guid workspace, Guid repository, Guid scan, Guid? root, int depth, int maxNodes,
        CancellationToken token)
    {
        var nodesQuery = database.DependencyNodes.AsNoTracking().Where(item => item.WorkspaceId == workspace &&
            item.RepositoryId == repository && item.RepositoryScanId == scan);
        var allEdges = database.DependencyEdges.AsNoTracking().Where(item => item.WorkspaceId == workspace &&
            item.RepositoryId == repository && item.RepositoryScanId == scan);
        List<ScanGraphNode> nodes;
        bool truncated;
        if (root is Guid rootId)
        {
            if (!await nodesQuery.AnyAsync(item => item.Id == rootId, token))
            {
                return null;
            }

            var fullEdges = await allEdges.OrderBy(item => item.TargetNodeId).ThenBy(item => item.SourceNodeId)
                .ThenBy(item => item.Kind).Take(50_001)
                .Select(item => new ScanGraphEdge(item.SourceNodeId, item.TargetNodeId, item.Kind, item.EvidenceKind))
                .ToListAsync(token);
            var impact = GraphTraversal.Impact(rootId, fullEdges, depth, maxNodes);
            var ids = impact.Nodes.ToArray();
            nodes = await nodesQuery.Where(item => ids.Contains(item.Id)).OrderBy(item => item.Id)
                .Select(item => new ScanGraphNode(item.Id, item.Kind, item.Label, item.Path)).ToListAsync(token);
            truncated = impact.Truncated || fullEdges.Count > 50_000;
        }
        else
        {
            nodes = await nodesQuery.OrderBy(item => item.Id).Take(maxNodes + 1)
                .Select(item => new ScanGraphNode(item.Id, item.Kind, item.Label, item.Path)).ToListAsync(token);
            truncated = nodes.Count > maxNodes;
            if (truncated)
            {
                nodes.RemoveAt(maxNodes);
            }
        }

        var nodeIds = nodes.Select(item => item.Id).ToArray();
        var edges = await allEdges.Where(item => nodeIds.Contains(item.SourceNodeId) && nodeIds.Contains(item.TargetNodeId))
            .OrderBy(item => item.SourceNodeId).ThenBy(item => item.TargetNodeId).ThenBy(item => item.Kind)
            .Take(2501).Select(item => new ScanGraphEdge(item.SourceNodeId, item.TargetNodeId, item.Kind, item.EvidenceKind))
            .ToListAsync(token);
        if (edges.Count == 2501)
        {
            edges.RemoveAt(2500);
            truncated = true;
        }

        return new ScanGraph(scan, nodes, edges, truncated);
    }

    private IQueryable<RepositoryScan> Owned(Guid workspace, Guid repository) =>
        database.RepositoryScans.AsNoTracking().Where(item => item.WorkspaceId == workspace && item.RepositoryId == repository);

    internal static ScanSummary Summarize(RepositoryScan scan) => new(scan.Id, scan.CommitSha, scan.DefaultBranch, scan.Status,
        scan.CreatedAtUtc, scan.StartedAtUtc, scan.FinishedAtUtc, scan.Progress, scan.CoverageJson);

    private static async Task<Page<T>> PageAsync<TEntity, T>(IQueryable<TEntity> query, Guid? cursor, int size,
        Expression<Func<TEntity, T>> project, Func<T, Guid> identity, bool descending, CancellationToken token)
        where TEntity : Entity
    {
        if (cursor is Guid after)
        {
            query = descending ? query.Where(item => item.Id.CompareTo(after) < 0) :
                query.Where(item => item.Id.CompareTo(after) > 0);
        }

        var ordered = descending ? query.OrderByDescending(item => item.Id) : query.OrderBy(item => item.Id);
        var rows = await ordered.Take(size + 1).Select(project).ToListAsync(token);
        var more = rows.Count > size;
        if (more)
        {
            rows.RemoveAt(size);
        }

        return new Page<T>(rows, more ? identity(rows[^1]) : null);
    }
}
