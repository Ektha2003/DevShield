using System.Text.Json;
using DevShield.Application;
using DevShield.Application.CodeRipple;
using Microsoft.EntityFrameworkCore;
using DevShield.Infrastructure.Pipeline;

namespace DevShield.Infrastructure.CodeRipple;

public sealed class RippleQueries(ApplicationDbContext database, IRepositoryCatalogService catalog)
{
    public async Task<RippleSummary?> SummaryAsync(Guid user, Guid workspace, Guid id, CancellationToken token)
    {
        var data = await LoadAsync(user, workspace, id, token);
        if (data is null)
        {
            return null;
        }

        var graph = await AccessibleAsync(user, workspace, data.Value.Run.RepositoryId, data.Value.Result.Graph, token);
        return new RippleSummary(data.Value.Run, data.Value.Result.Changes, data.Value.Result.Coverage,
            graph.Nodes.Select(item => item.RepositoryId).Distinct().Order().ToArray(),
            graph.Nodes.Where(item => item.Project is not null).Select(item => item.Project!)
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(), graph.Paths, graph.Truncated);
    }

    public async Task<RippleGraphView?> GraphAsync(Guid user, Guid workspace, Guid id, CancellationToken token)
    {
        var data = await LoadAsync(user, workspace, id, token);
        return data is null ? null : new RippleGraphView(data.Value.Run,
            await AccessibleAsync(user, workspace, data.Value.Run.RepositoryId, data.Value.Result.Graph, token));
    }

    public async Task<RippleChanges<ApiChange>?> ApiAsync(Guid user, Guid workspace, Guid id, CancellationToken token)
    {
        var data = await LoadAsync(user, workspace, id, token);
        return data is null ? null : new RippleChanges<ApiChange>(data.Value.Run, data.Value.Result.ApiChanges,
            data.Value.Result.Coverage);
    }

    public async Task<RippleChanges<SchemaChange>?> SchemaAsync(Guid user, Guid workspace, Guid id, CancellationToken token)
    {
        var data = await LoadAsync(user, workspace, id, token);
        return data is null ? null : new RippleChanges<SchemaChange>(data.Value.Run, data.Value.Result.SchemaChanges,
            data.Value.Result.Coverage);
    }

    private async Task<(RippleRunView Run, RippleResult Result)?> LoadAsync(Guid user, Guid workspace, Guid id,
        CancellationToken token)
    {
        var run = await database.AnalysisRuns.AsNoTracking().SingleOrDefaultAsync(item => item.WorkspaceId == workspace &&
            item.Id == id && (item.AnalyzerVersion == RippleQueue.Version || item.AnalyzerVersion == PipelineQueue.Version), token);
        if (run is null || await catalog.FindAsync(user, workspace, run.RepositoryId, token) is null)
        {
            return null;
        }

        var result = run.ImpactResultJson is { } json ? JsonSerializer.Deserialize<RippleResult>(json, RippleQueue.Json) : null;
        return (RippleQueue.View(run), result ?? new RippleResult([], [], [], new RippleGraph([], [], [], false), []));
    }

    private async Task<RippleGraph> AccessibleAsync(Guid user, Guid workspace, Guid provider, RippleGraph graph,
        CancellationToken token)
    {
        var allowed = new HashSet<Guid> { provider };
        foreach (var consumer in graph.Nodes.Select(node => node.RepositoryId).Distinct().Where(id => id != provider))
        {
            if (await catalog.FindAsync(user, workspace, consumer, token) is not null)
            {
                allowed.Add(consumer);
            }
        }

        return Filter(graph, allowed);
    }

    internal static RippleGraph Filter(RippleGraph graph, IReadOnlySet<Guid> allowed)
    {
        var nodes = graph.Nodes.Where(node => allowed.Contains(node.RepositoryId)).ToArray();
        var ids = nodes.Select(node => node.Id).ToHashSet(StringComparer.Ordinal);
        bool EdgeVisible(RippleEdge edge) => ids.Contains(edge.SourceId) && ids.Contains(edge.TargetId);
        return new RippleGraph(nodes, graph.Edges.Where(EdgeVisible).ToArray(),
            graph.Paths.Where(path => ids.Contains(path.NodeId) && ids.Contains(path.RootId) &&
                path.Steps.All(EdgeVisible)).ToArray(), graph.Truncated);
    }
}
