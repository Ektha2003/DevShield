using DevShield.Analysis.IntentLock;
using DevShield.Analysis.Scanning;
using DevShield.Application.IntentLock;
using DevShield.Application.Scanning;

namespace DevShield.UnitTests;

public sealed class VerificationCoverageTests
{
    [Theory]
    [InlineData("actions/checkout@main", false)]
    [InlineData("./.github/actions/setup", false)]
    [InlineData("actions/checkout@11d5960a326750d5838078e36cf38b85af677262", true)]
    public void RequiresImmutableActionReferences(string action, bool supported) =>
        Assert.Equal(supported, RecipeTrust.Supported($"jobs:\n  ci:\n    steps:\n      - uses: {action}\n"));

    [Fact]
    public void RejectsChangesToVerificationInputsIncludingRenames()
    {
        var work = new IntentWork("base", "base", "head", [new("web/App.ts", null, "modified", null)], true, null);
        Assert.False(RecipeTrust.ChangesVerification(work));
        Assert.True(RecipeTrust.ChangesVerification(work with { Complete = false }));
        Assert.True(RecipeTrust.ChangesVerification(work with { Files = [new("a", "ci/tests/check.js", "renamed", null)] }));
        Assert.True(RecipeTrust.ChangesVerification(work with { Files = [new(".github/workflows/test.yml", null, "added", null)] }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SeparatesMatchingContractFromDuplicateController(bool duplicate)
    {
        const string controller = """[Route("api/orders")] class OrdersController { [HttpPost("checkout")] public void Run() { Unknown(); } }""";
        var files = new List<ScanSourceFile>
        {
            new("Orders.cs","1",10,"CSharp",controller),
            new("openapi.json","2",10,"OpenApi","""{"openapi":"3.0.0","paths":{"/api/orders/checkout":{"post":{}}}}"""),
            new("view.js","3",10,"JavaScript","export function load() { return fetch('/api/orders/checkout', { method: 'POST' }) }"),
            new("bad.cs","4",10,"CSharp","class {")
        };
        if (duplicate) files.Add(new("Other.cs","5",10,"CSharp", controller.Replace("OrdersController","OtherController")));
        var source = new SourceSnapshot(files, [], new FileInventory(files.Count+2,files.Count,1,1));
        var graph = await new RepositoryGraphIndexer(new TypeScriptIndexer(null)).IndexAsync(source, "example", new ScanLimits(), default);
        Assert.Equal(duplicate, graph.Limitations.Contains("ambiguous-local-api-target"));
        Assert.Equal(duplicate ? 0 : 2, graph.Edges.Count(edge => edge.Kind == "ConsumesApi"));
        var report = graph.Coverage(source)!;
        Assert.Equal(1, report.Failed);
        Assert.Equal(files.Count-1, report.Analysed);
        Assert.Contains(report.Issues, i => i.Path == "Orders.cs" && i.Line == 1 && i.Reason == "csharp-unresolved-invocations");
    }
}
