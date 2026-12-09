using DevShield.Analysis.Scanning;
using DevShield.Application.Scanning;

namespace DevShield.UnitTests;

public sealed class ScanAnalysisTests
{
    [Theory]
    [InlineData("Api/Orders.cs", "CSharp")]
    [InlineData("Api/X.csproj", "Project")]
    [InlineData("Solution.slnx", "Solution")]
    [InlineData("Api/Migrations/Schema.cs", "EfMigration")]
    [InlineData("Web/view.jsx", "JavaScript")]
    [InlineData("api/openapi.yaml", "OpenApi")]
    [InlineData("packages/node_modules/lib.ts", null)]
    [InlineData("api/.env.production.json", null)]
    [InlineData("api/appsettings.json", null)]
    [InlineData("api/openapi-credentials.json", null)]
    [InlineData("source/../hidden.cs", null)]
    [InlineData("Api/skip/hidden.cs", null)]
    public void SelectsSupportedFilesAndFiltersSensitivePaths(string path, string? expected) =>
        Assert.Equal(expected, ScanFileSelection.Kind(path, new ScanLimits { ExcludedDirectories = ["skip"] }));

    [Fact]
    public void ImpactTraversesReverseDependenciesWithCycleAndDepthLimits()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var third = Guid.NewGuid();
        ScanGraphEdge[] edges =
        [
            new(second, first, "References", "Semantic"),
            new(first, second, "Calls", "Semantic"),
            new(third, second, "Imports", "Static")
        ];
        var complete = GraphTraversal.Impact(first, edges, 2, 10);
        Assert.False(complete.Truncated);
        Assert.Equal(3, complete.Nodes.Count);
        var capped = GraphTraversal.Impact(first, edges, 1, 10);
        Assert.True(capped.Truncated);
        Assert.Equal(2, capped.Nodes.Count);
    }

    [Fact]
    public void RoslynSeparatesResolvedCallsAndTypesFromRouteSyntax()
    {
        const string path = "Api/OrdersController.cs";
        const string code = """
            namespace Fixture;
            interface IService { ItemDto Read(); }
            class ItemDto { public int Id { get; set; } }
            class Service : IService { public ItemDto Read() => new(); }
            [Route("api/[controller]")]
            class OrdersController {
              private readonly IService service;
              public OrdersController(IService service) { this.service = service; }
              [HttpGet("list")] public ItemDto Get() => service.Read();
            }
            """;
        var graph = new ScanGraphBuilder(new ScanLimits());
        graph.Node(new IndexedNode(ScanGraphBuilder.File(path), "File", path, path, 0, "Inventory"));
        new CSharpIndexer().Index([new(path, "fixture", code.Length, "CSharp", code)], graph, default);
        Assert.Contains(graph.Nodes.Values, item => item.Kind == "Dto");
        Assert.Contains(graph.Nodes.Values, item => item.Kind == "Namespace");
        Assert.Contains(graph.Edges, item => item is { Kind: "Implements", Evidence: "Semantic" });
        Assert.Contains(graph.Edges, item => item is { Kind: "Calls", Evidence: "Semantic" });
        Assert.Contains(graph.Edges, item => item is { Kind: "References", Evidence: "Semantic" });
        Assert.Contains(graph.Endpoints, item => item is { Method: "GET", Route: "/api/Orders/list", Evidence: "Syntax" });
    }
}
