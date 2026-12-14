using DevShield.Application.Scanning;

namespace DevShield.Analysis.Scanning;

public sealed record IndexedNode(string Key, string Kind, string Label, string? Path, int Line, string Evidence);
public sealed record IndexedEdge(string Source, string Target, string Kind, string Evidence);
public sealed record IndexedEndpoint(string Path, string Method, string Route, string Evidence);
public sealed record IndexedContract(string Path, string Format, string Hash);

public sealed class ScanGraphBuilder(ScanLimits limits)
{
    public readonly Dictionary<string, IndexedNode> Nodes = new(StringComparer.Ordinal);
    public readonly HashSet<IndexedEdge> Edges = [];
    public readonly HashSet<IndexedEndpoint> Endpoints = [];
    public readonly List<IndexedContract> Contracts = [];
    public readonly HashSet<string> Limitations = new(StringComparer.Ordinal);

    private readonly HashSet<string> failed = new(StringComparer.Ordinal);
    private readonly List<ScanIssue> issues = [];

    public void Issue(string reason, string path, int? line = null, bool fatal = false)
    {
        Limitations.Add(reason);
        if (fatal) failed.Add(path);
        var issue = new ScanIssue(reason, path, line);
        if (issues.Count < 100 && !issues.Contains(issue)) issues.Add(issue);
    }

    public FileCoverage? Coverage(SourceSnapshot source)
    {
        if (source.Inventory is not { } inventory) return null;
        var read = source.Files.Count(file => file.Text is not null);
        return new FileCoverage(inventory, Limitations.Contains("scan-time-limit") ? null : read - failed.Count,
            failed.Count, inventory.Eligible - read, issues.ToArray());
    }

    public void Node(IndexedNode node)
    {
        if (Nodes.Count >= limits.MaxNodes)
        {
            Limitations.Add("graph-node-limit");
            return;
        }

        Nodes.TryAdd(node.Key, node);
    }

    public void Edge(string source, string target, string kind, string evidence)
    {
        if (!Nodes.ContainsKey(source) || !Nodes.ContainsKey(target))
        {
            return;
        }

        if (Edges.Count >= limits.MaxEdges)
        {
            Limitations.Add("graph-edge-limit");
            return;
        }

        Edges.Add(new IndexedEdge(source, target, kind, evidence));
    }

    public void Endpoint(IndexedEndpoint endpoint, string owner)
    {
        if (endpoint.Route.Length is < 1 or > 500 || System.Text.Encoding.UTF8.GetByteCount(endpoint.Route) > 500)
        {
            Limitations.Add("unsupported-endpoint");
            return;
        }

        var key = $"endpoint:{endpoint.Method}:{endpoint.Route}:{endpoint.Path}";
        Node(new IndexedNode(key, "ApiEndpoint", $"{endpoint.Method} {endpoint.Route}", endpoint.Path, 0, endpoint.Evidence));
        if (Nodes.ContainsKey(key))
        {
            Endpoints.Add(endpoint);
            Edge(owner, key, "Contains", endpoint.Evidence);
        }
    }

    public static string File(string path) => $"file:{path}";
    public static string Project(string path) => $"project:{path}";
}
