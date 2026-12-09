using DevShield.Application.Scanning;

namespace DevShield.Analysis.Scanning;

public sealed class RepositoryGraphIndexer(TypeScriptIndexer typeScript)
{
    public const string Version = "index-v2";

    public static ScanGraphBuilder Inventory(SourceSnapshot snapshot, string repository, ScanLimits limits)
    {
        var graph = new ScanGraphBuilder(limits);
        graph.Limitations.UnionWith(snapshot.Limitations);
        graph.Node(new IndexedNode("repo", "Repository", repository, null, 0, "Inventory"));
        var sources = snapshot.Files.Where(file => file.Text is not null).ToArray();
        var projects = sources.Where(file => file.Kind == "Project").Select(file => file.Path).ToArray();
        foreach (var project in projects)
        {
            var key = ScanGraphBuilder.Project(project);
            graph.Node(new IndexedNode(key, "Project", project, project, 0, "Inventory"));
            graph.Edge("repo", key, "Contains", "Inventory");
        }

        foreach (var file in sources)
        {
            var key = ScanGraphBuilder.File(file.Path);
            var project = CSharpIndexer.ProjectFor(file.Path, projects);
            graph.Node(new IndexedNode(key, "File", file.Path, file.Path, 0, "Inventory"));
            graph.Edge(project is null ? "repo" : ScanGraphBuilder.Project(project), key, "Contains", "Inventory");
        }

        return graph;
    }

    public static void IndexServer(SourceSnapshot snapshot, ScanGraphBuilder graph, CancellationToken token)
    {
        ProjectIndexer.Index(snapshot.Files, graph, token);
        new CSharpIndexer().Index(snapshot.Files, graph, token);
        var openApi = new OpenApiIndexer();
        foreach (var file in snapshot.Files.Where(file => file.Kind == "OpenApi"))
        {
            openApi.Index(file, graph, token);
        }
    }

    public Task IndexClientAsync(SourceSnapshot snapshot, ScanGraphBuilder graph, ScanLimits limits, CancellationToken token) =>
        typeScript.IndexAsync(snapshot.Files, graph, limits, token);

    public async Task<ScanGraphBuilder> IndexAsync(SourceSnapshot snapshot, string repository, ScanLimits limits,
        CancellationToken token)
    {
        var graph = Inventory(snapshot, repository, limits);
        IndexServer(snapshot, graph, token);
        await IndexClientAsync(snapshot, graph, limits, token);
        return graph;
    }
}
