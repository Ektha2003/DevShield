using DevShield.Analysis.CodeRipple;
using DevShield.Application.CodeRipple;
using DevShield.Application.IntentLock;
using DevShield.Domain;

namespace DevShield.UnitTests;

public sealed class CodeRippleTests
{
    [Fact]
    public void CSharpComparisonDetectsRenamedDtoPropertySignatureAndHttpMethodChange()
    {
        const string before = """
            namespace Shop;
            public class CheckoutDto { public string Code { get; set; } }
            [Route("api/orders")]
            public class OrdersController { [HttpPost("checkout")] public string Checkout(int value) => ""; }
            class Unchanged { public void Keep() {} }
            """;
        const string after = """
            namespace Shop;
            public class CheckoutDto { public string DiscountCode { get; set; } }
            [Route("api/orders")]
            public class OrdersController { [HttpPut("checkout")] public string Checkout(string value) => ""; }
            class Unchanged { public void Keep() { /* comment */ } }
            """;

        var changes = new SourceComparer().Compare(new("Checkout.cs", null, "modified", null),
            Pair(before, after), new HashSet<string>(), default);
        Assert.Contains(changes, item => item.Kind == "DtoPropertyRemoved" && item.Symbol == "Shop.CheckoutDto.Code");
        Assert.Contains(changes, item => item.Kind == "DtoPropertyAdded" && item.Symbol == "Shop.CheckoutDto.DiscountCode");
        Assert.Contains(changes, item => item.Kind == "MethodSignatureChanged");
        Assert.Contains(changes, item => item.Kind == "ControllerHttpMethodChanged");
        Assert.DoesNotContain(changes, item => item.Symbol?.Contains("Unchanged", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void OpenApiComparisonClassifiesDirectionalSchemasAndRemovedOperations()
    {
        const string before = """
            openapi: 3.0.3
            paths:
              /legacy:
                get:
                  responses:
                    "200": {}
              /checkout:
                post:
                  requestBody:
                    content:
                      application/json:
                        schema:
                          type: object
                          properties:
                            code:
                              type: string
                              enum: [standard, vip]
                  responses:
                    "200":
                      content:
                        application/json:
                          schema:
                            type: object
                            properties:
                              total: { type: number }
                              discount: { type: number }
                    "204": {}
            """;
        const string after = """
            openapi: 3.0.3
            paths:
              /checkout:
                post:
                  parameters:
                    - name: Store
                      in: header
                      required: true
                      schema: { type: string }
                  requestBody:
                    content:
                      application/json:
                        schema:
                          type: object
                          required: [code]
                          properties:
                            code:
                              type: string
                              enum: [standard]
                            customer:
                              type: string
                  responses:
                    "200":
                      content:
                        application/json:
                          schema:
                            type: object
                            properties:
                              total: { type: string }
                    "202": {}
            """;
        var changes = new OpenApiCompatibilityComparer().Compare(new("openapi.yaml", "openapi.yaml"), Pair(before, after), default);
        Assert.Contains(changes, item => item is { Kind: "EndpointRemoved", Route: "/legacy", Compatibility: ApiCompatibility.Breaking });
        Assert.Contains(changes, item => item is { Kind: "RequestParameterRequired", Compatibility: ApiCompatibility.Breaking });
        Assert.Contains(changes, item => item is { Kind: "ResponseCodeRemoved", Compatibility: ApiCompatibility.Breaking });
        Assert.Contains(changes, item => item is { Kind: "ResponseCodeAdded", Compatibility: ApiCompatibility.PotentiallyBreaking });
        Assert.Contains(changes, item => item is { Kind: "PropertyTypeChanged", Compatibility: ApiCompatibility.Breaking });
        Assert.Contains(changes, item => item is { Kind: "PropertyRemoved", Compatibility: ApiCompatibility.Breaking });
        Assert.Contains(changes, item => item is { Kind: "EnumNarrowed", Compatibility: ApiCompatibility.Breaking });
        Assert.Contains(changes, item => item is { Kind: "PropertyRequirednessChanged", Compatibility: ApiCompatibility.Breaking });
        Assert.Contains(changes, item => item is { Kind: "OptionalPropertyAdded", Compatibility: ApiCompatibility.NonBreaking });
    }

    [Fact]
    public void OpenApiMethodReplacementAndUnavailableContractAreDistinct()
    {
        var comparer = new OpenApiCompatibilityComparer();
        var path = new RippleArtifactPair("openapi.json", "openapi.json");
        const string before = """{"openapi":"3.0.3","paths":{"/checkout":{"post":{"responses":{"200":{}}}}}}""";
        var change = comparer.Compare(path, Pair(before, before.Replace("post", "put", StringComparison.Ordinal)), default);
        Assert.Contains(change, item => item is { Kind: "HttpMethodChanged", Method: "POST" });
        Assert.Equal(ApiCompatibility.Unknown, Assert.Single(comparer.Compare(path, null, default)).Compatibility);
    }

    [Fact]
    public void EfMigrationReportsNewDestructiveUpOperationsWithoutCountingDownOrOldOperations()
    {
        const string before = """
            class Migration1 : Migration {
              protected override void Up(MigrationBuilder m) { m.DropTable(name: "Earlier"); }
            }
            """;
        const string after = """
            class Migration1 : Migration {
              protected override void Up(MigrationBuilder m) {
                m.DropTable(name: "Earlier");
                m.DropColumn(name: "Discount", table: "Orders");
                if (enabled) { m.RenameColumn(name: "Code", table: "Orders", newName: "Coupon"); }
                m.AlterColumn<string>(name: "Customer", table: "Orders", type: "text",
                    nullable: false, oldType: "varchar(200)", oldNullable: true);
              }
              protected override void Down(MigrationBuilder m) { m.DropTable(name: "DownOnly"); }
            }
            """;
        var changes = new EfMigrationComparer().Compare(new("Migrations/Migration1.cs", null, "modified", null),
            Pair(before, after), new HashSet<string>(), default);
        Assert.Equal(3, changes.Count);
        Assert.Contains(changes, change => change is { Operation: "DropColumn", Confidence: FindingConfidence.Confirmed });
        Assert.Contains(changes, change => change is { Operation: "RenameColumn", Confidence: FindingConfidence.Medium });
        Assert.Contains(changes, change => change is { Operation: "AlterColumn", OldNullable: true, NewNullable: false,
            OldType: "varchar(200)", NewType: "text" });
    }

    [Fact]
    public void ReverseTraversalReportsDirectAndTransitivePathsAndLeavesDisconnectedComponentOut()
    {
        var repo = Guid.NewGuid();
        RippleNode[] nodes = new[] { "api", "client", "screen", "unaffected" }
            .Select(id => new RippleNode(id, repo, "head", "Head", "File", id, id, "Shop.csproj")).ToArray();
        RippleEdge[] edges =
        [
            new("client", "api", "ConsumesApi", FindingConfidence.Medium, "Literal call"),
            new("screen", "client", "Imports", FindingConfidence.High, "Indexed reference"),
            new("api", "screen", "References", FindingConfidence.Low, "Cycle")
        ];
        var graph = RippleTraversal.Trace(nodes, edges, ["api"], 2, 10);
        Assert.False(graph.Truncated);
        Assert.DoesNotContain(graph.Nodes, node => node.Id == "unaffected");
        var transitive = Assert.Single(graph.Paths, path => path.NodeId == "screen");
        Assert.Equal(2, transitive.Distance);
        Assert.Equal(FindingConfidence.Medium, transitive.Confidence);
        Assert.Equal(["ConsumesApi", "Imports"], transitive.Steps.Select(step => step.Kind));
        Assert.True(RippleTraversal.Trace(nodes, edges, ["api"], 1, 10).Truncated);
    }

    private static CheckedFile Pair(string before, string after) => new(
        new RuleArtifact(ArtifactState.Present, before), new RuleArtifact(ArtifactState.Present, after));
}
