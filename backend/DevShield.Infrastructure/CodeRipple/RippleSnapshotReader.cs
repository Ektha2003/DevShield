using DevShield.Analysis;
using DevShield.Analysis.Scanning;
using DevShield.Application;
using DevShield.Application.CodeRipple;
using DevShield.Application.Scanning;
using DevShield.Domain;
using Microsoft.EntityFrameworkCore;

namespace DevShield.Infrastructure.CodeRipple;

internal sealed record RippleSnapshot(RippleNode[] Nodes, RippleEdge[] Edges, string[] ContractPaths,
    SourceSnapshot? Source, bool Partial, FileCoverage? Details = null)
{
    public static RippleSnapshot Empty { get; } = new([], [], [], null, true);
}

public sealed class RippleSnapshotReader(ApplicationDbContext database, ICodeRippleSource git,
    IRepositoryScanSource source, ScanLimits limits, TypeScriptIndexer typeScript)
{
    internal async Task<RippleSnapshot> ReadLocalAsync(Guid workspace, Guid repository, long installation, long providerId,
        string commit, string side, ISet<string> coverage, CancellationToken token)
    {
        var cached = await database.RepositoryScans.AsNoTracking().Where(item => item.WorkspaceId == workspace &&
            item.RepositoryId == repository && item.CommitSha == commit && !item.AnalyzerVersion.StartsWith("index-v2") &&
            (item.Status == ScanStatus.Completed || item.Status == ScanStatus.Partial))
            .OrderBy(item => item.Status == ScanStatus.Completed ? 0 : 1).ThenByDescending(item => item.CreatedAtUtc)
            .ThenByDescending(item => item.Id).FirstOrDefaultAsync(token);
        if (cached is not null)
        {
            var snapshot = await ReadStoredAsync(cached, side, 15_000, 50_000, token);
            var report = cached.CoverageJson is null ? null :
                System.Text.Json.JsonSerializer.Deserialize<StoredCoverage>(cached.CoverageJson,
                    System.Text.Json.JsonSerializerOptions.Web);
            if (snapshot.Partial)
            {
                if (report?.Limitations is { Length: > 0 } reasons)
                    coverage.UnionWith(reasons.Select(item => $"{side}:{item}"));
                else
                    coverage.Add($"{side}-graph-partial");
            }
            return snapshot with { Details = report?.Details };
        }

        try
        {
            var pin = await git.PinRevisionAsync(installation, providerId, commit, token);
            var files = await source.ReadAsync(installation, pin, limits, token);
            var graph = await new RepositoryGraphIndexer(typeScript).IndexAsync(files, pin.FullName, limits, token);
            var names = graph.Nodes.Keys.ToDictionary(key => key, key => $"{side}:{repository:N}:{AnalysisInputFingerprint.Compute([key])}",
                StringComparer.Ordinal);
            var projects = files.Files.Where(file => file.Text is not null && file.Kind is "Project" or "PackageManifest")
                .Select(file => file.Path).ToArray();
            var nodes = graph.Nodes.Values.Select(node => new RippleNode(names[node.Key], repository, commit, side,
                node.Kind, node.Label, node.Path, Project(node.Path, projects, node.Kind))).ToArray();
            var edges = graph.Edges.Select(edge => Edge(names[edge.Source], names[edge.Target], edge.Kind, edge.Evidence)).ToArray();
            var partial = graph.Limitations.Count > 0;
            if (partial)
            {
                coverage.UnionWith(graph.Limitations.Select(item => $"{side}:{item}"));
            }

            return new RippleSnapshot(nodes, edges, graph.Contracts.Select(contract => contract.Path).ToArray(), files, partial, graph.Coverage(files));
        }
        catch (GitHubUnavailableException)
        {
            coverage.Add($"{side}-graph-unavailable");
            return RippleSnapshot.Empty;
        }
    }

    private sealed record StoredCoverage(string[]? Limitations, FileCoverage? Details);

    internal async Task<RippleSnapshot?> ReadConsumerAsync(Guid workspace, RippleMapping mapping, CancellationToken token)
    {
        if (mapping.ConsumerScanId is not Guid id)
        {
            return null;
        }

        var scan = await database.RepositoryScans.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id &&
            item.WorkspaceId == workspace && item.RepositoryId == mapping.Mapping.ConsumerRepositoryId &&
            item.CommitSha == mapping.ConsumerCommit && (item.Status == ScanStatus.Completed || item.Status == ScanStatus.Partial), token);
        return scan is null ? null : await ReadStoredAsync(scan, "Consumer", 4_000, 8_000, token);
    }

    private async Task<RippleSnapshot> ReadStoredAsync(RepositoryScan scan, string side, int nodeLimit, int edgeLimit,
        CancellationToken token)
    {
        var nodes = await database.DependencyNodes.AsNoTracking().Where(item => item.WorkspaceId == scan.WorkspaceId &&
            item.RepositoryId == scan.RepositoryId && item.RepositoryScanId == scan.Id)
            .OrderBy(item => item.Id).Take(nodeLimit + 1).ToListAsync(token);
        var rawEdges = await database.DependencyEdges.AsNoTracking().Where(item => item.WorkspaceId == scan.WorkspaceId &&
            item.RepositoryId == scan.RepositoryId && item.RepositoryScanId == scan.Id)
            .OrderBy(item => item.SourceNodeId).ThenBy(item => item.TargetNodeId).ThenBy(item => item.Kind)
            .Take(edgeLimit + 1).ToListAsync(token);
        var paths = await database.ApiContracts.AsNoTracking().Where(item => item.WorkspaceId == scan.WorkspaceId &&
            item.RepositoryId == scan.RepositoryId && item.RepositoryScanId == scan.Id)
            .OrderBy(item => item.Path).Select(item => item.Path).Take(101).ToArrayAsync(token);
        string Id(Guid id) => $"{side}:{scan.RepositoryId:N}:{id:N}";
        var projects = nodes.Where(item => item.Path is not null &&
            (item.Kind == "Project" || item.Kind == "File" &&
                item.Path.Split('/')[^1].Equals("package.json", StringComparison.OrdinalIgnoreCase)))
            .Select(item => item.Path!).Distinct(StringComparer.Ordinal).ToArray();
        var subset = nodes.Take(nodeLimit).Select(item => new RippleNode(Id(item.Id), scan.RepositoryId,
            scan.CommitSha, side, item.Kind, item.Label ?? item.Kind, item.Path, Project(item.Path, projects, item.Kind))).ToArray();
        var ids = subset.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var edges = rawEdges.Take(edgeLimit).Select(item => Edge(Id(item.SourceNodeId), Id(item.TargetNodeId), item.Kind, item.EvidenceKind))
            .Where(item => ids.Contains(item.SourceId) && ids.Contains(item.TargetId)).ToArray();
        return new RippleSnapshot(subset, edges, paths.Take(100).ToArray(), null,
            scan.Status == ScanStatus.Partial || nodes.Count > nodeLimit || rawEdges.Count > edgeLimit || paths.Length > 100);
    }

    private static string? Project(string? path, string[] candidates, string kind)
    {
        if (path is null)
        {
            return null;
        }

        if (kind == "Project")
        {
            return path;
        }

        return CSharpIndexer.ProjectFor(path, candidates);
    }

    private static RippleEdge Edge(string from, string to, string kind, string? evidence) => new(from, to, kind,
        evidence == "Semantic" ? FindingConfidence.High : evidence is "Static" or "Contract" ? FindingConfidence.Medium :
            FindingConfidence.Low,
        evidence == "Semantic" ? $"The indexed source resolves this {kind} relationship to its target." :
            $"The indexed {kind} relationship is based on {evidence?.ToLowerInvariant() ?? "unclassified"} evidence.");
}
