using System.Text.Json;
using DevShield.Analysis.IntentLock;
using DevShield.Application.IntentLock;
using DevShield.Domain;

namespace DevShield.UnitTests;

public sealed class IntentLockTests
{
    private static readonly IntentEvaluator Evaluator = new();
    private static readonly TestSelector Test = new(123, ".github/workflows/check.yml", new string('a', 64), "Verify");

    [Theory]
    [InlineData("src/**/*.cs", "src/Service.cs", true)]
    [InlineData("src/**/*.cs", "src/x/y/Service.cs", true)]
    [InlineData("src/*.cs", "src/x/Service.cs", false)]
    [InlineData("src/Service?.cs", "src/Service1.cs", true)]
    [InlineData("src/**", "Src/Service.cs", false)]
    [InlineData("**/*.cs", "Service.cs", true)]
    [InlineData("src/**", "src", false)]
    [InlineData("a/**/b/**", "a/z/b", false)]
    [InlineData("a/**/b/**", "a/z/b/c", true)]
    [InlineData("a/b[1].cs", "a/b[1].cs", true)]
    [InlineData("src/**/Auth*.cs", "src/AuthService.cs", true)]
    public void GlobMatchesOnlyCanonicalSegments(string glob, string path, bool matches) =>
        Assert.Equal(matches, IntentValidation.Glob(glob).IsMatch(path));

    [Theory]
    [InlineData("../src/**")]
    [InlineData("/src/**")]
    [InlineData("src/../**")]
    [InlineData("src/a**.cs")]
    public void AmbiguousOrTraversalPatternsAreRejected(string glob) =>
        Assert.Throws<IntentValidationException>(() => IntentValidation.Glob(glob));

    [Fact]
    public void ProtectedPathsWinOverBroaderApprovalAndDuplicatesAreRejected()
    {
        var scope = new IntentDefinition(["src/**"], ["src/Auth/**"]);
        var result = Assert.Single(Evaluate(scope, [new("src/Auth/Login.cs", null, "modified", null)]));
        Assert.Equal("intent:path:1", result.RuleId);
        Assert.Equal(FindingCategory.ConfirmedViolation, result.Category);
        Assert.Throws<IntentValidationException>(() => IntentValidation.Validate(
            new WriteIntent("Scope", "Duplicated pattern", "main", new(["src/**"], ["src/**"]))));
    }

    [Fact]
    public void AllowedChangeProducesNoFinding() =>
        Assert.Empty(Evaluate(new IntentDefinition(["src/**"]), [new("src/Checkout.cs", null, "modified", null)]));

    [Fact]
    public void ForbiddenPathsAndProtectedRenameOriginsAreConfirmed()
    {
        var findings = Evaluate(new IntentDefinition(["src/**"], ["guard/**"]),
            [new("src/Moved.cs", "guard/Source.cs", "renamed", "@@ -1 +4 @@\n+changed"),
             new("README.md", null, "added", "@@ -0,0 +9 @@\n+example")]);
        Assert.Contains(findings, item => item.Path == "guard/Source.cs" && item.RuleId == "intent:path:1" &&
            item.Category == FindingCategory.ConfirmedViolation && item.Line is null);
        Assert.Contains(findings, item => item.Path == "README.md" && item.RuleId == "intent:scope" && item.Line == 9);
        Assert.DoesNotContain(findings, item => item.Path == "src/Moved.cs");
    }

    [Fact]
    public void MissingIntentAndEvidenceRemainUnknownEvenWithOverride()
    {
        var rule = new PolicyRule("test", new IntentRuleSpec(ProtectionRuleType.RequiredRegressionTest, Test: Test));
        var rows = Evaluate(null, [], [rule], [new(Guid.NewGuid(), "test", null)]);
        Assert.Equal(2, rows.Count);
        Assert.All(rows, item =>
        {
            Assert.Equal(FindingCategory.IncompleteVerification, item.Category);
            Assert.Null(item.OverrideId);
        });
    }

    [Fact]
    public void ExactPathExceptionRetainsAndLabelsTheFinding()
    {
        var exception = new PinnedOverride(Guid.NewGuid(), "intent:scope", "other/A.cs");
        var findings = Evaluate(new IntentDefinition(["src/**"]),
            [new("other/A.cs", null, "modified", null), new("other/B.cs", null, "modified", null)],
            overrides: [exception]);
        Assert.Equal(exception.Id, findings.Single(item => item.Path == "other/A.cs").OverrideId);
        Assert.Null(findings.Single(item => item.Path == "other/B.cs").OverrideId);
    }

    [Fact]
    public void ExplicitAssertionsAndTrustedFailedJobsProduceConfirmedFindings()
    {
        var expected = JsonSerializer.SerializeToElement(true);
        PolicyRule[] rules =
        [
            new("config", new(ProtectionRuleType.BehaviourAssertion, "config.json", "/discount",
                Assertion: "json-equals", Expected: expected)),
            new("job", new(ProtectionRuleType.BehaviourAssertion, Test: Test, Assertion: "test"))
        ];
        var findings = Evaluate(new IntentDefinition(["src/**"]), [], rules, artifacts: new Dictionary<string, CheckedFile>
        {
            ["config.json"] = new(new(ArtifactState.Present, """{"discount":true}"""),
                new(ArtifactState.Present, """{"discount":false}"""))
        }, tests: new Dictionary<TestSelector, TestProof> { [Test] = new("fail", "Trusted job failed.", 1, 1, 10) });
        Assert.Equal(2, findings.Count);
        Assert.All(findings, finding => Assert.Equal(FindingCategory.ConfirmedViolation, finding.Category));
    }

    [Fact]
    public void MethodAndReferencedContractShapeChangesAreDetected()
    {
        PolicyRule[] rules =
        [
            new("method", new(ProtectionRuleType.ProtectedMethodSignature, "A.cs", "N.A::Run")),
            new("api", new(ProtectionRuleType.ProtectedApiContract, "openapi.json", "/checkout", "POST"))
        ];
        const string contract = """
            {"openapi":"3.0.3","paths":{"/checkout":{"post":{"responses":{"200":{"content":{"application/json":
            {"schema":{"$ref":"#/components/schemas/Result"}}}}}}}},"components":{"schemas":{"Result":{"type":"string"}}}}
            """;
        var findings = Evaluate(new IntentDefinition(["**"]), [], rules, artifacts: new Dictionary<string, CheckedFile>
        {
            ["A.cs"] = new(new(ArtifactState.Present, "namespace N; class A { public void Run(int id) {} }"),
                new(ArtifactState.Present, "namespace N; class A { public void Run(string id) {} }")),
            ["openapi.json"] = new(new(ArtifactState.Present, contract),
                new(ArtifactState.Present, contract.Replace("string", "integer", StringComparison.Ordinal)))
        });
        Assert.Equal(2, findings.Count);
        Assert.All(findings, finding => Assert.Equal(FindingCategory.ConfirmedViolation, finding.Category));
        Assert.Equal(1, findings.Single(item => item.RuleId == "method").Line);
    }

    [Fact]
    public void ImportsOnlyChangesArePotentialAndExternalReferencesAreUnknown()
    {
        var findings = Evaluate(new IntentDefinition(["**"]), [], [new("method",
            new(ProtectionRuleType.ProtectedMethodSignature, "A.cs", "N.A::Run")), new("api",
            new(ProtectionRuleType.ProtectedApiContract, "openapi.yaml", "/checkout", "POST"))],
            artifacts: new Dictionary<string, CheckedFile>
            {
                ["A.cs"] = new(new(ArtifactState.Present, "using Old; namespace N; class A { public void Run(Type id) {} }"),
                    new(ArtifactState.Present, "using New; namespace N; class A { public void Run(Type id) {} }")),
                ["openapi.yaml"] = new(new(ArtifactState.Present, "openapi: 3.0.3\npaths:\n  /checkout:\n    post: {}"),
                    new(ArtifactState.Present, "openapi: 3.0.3\npaths:\n  /checkout:\n    post:\n      $ref: https://example.com/external"))
            });
        Assert.Equal(FindingCategory.PotentialImpact, findings.Single(item => item.RuleId == "method").Category);
        Assert.Equal(FindingCategory.IncompleteVerification, findings.Single(item => item.RuleId == "api").Category);
    }

    [Fact]
    public void SignatureCommentsAndEquivalentJsonNumberFormattingDoNotReportViolations()
    {
        var findings = Evaluate(new IntentDefinition(["**"]), [], [new("method",
            new(ProtectionRuleType.ProtectedMethodSignature, "A.cs", "N.A::Run")), new("config",
            new(ProtectionRuleType.ProtectedConfiguration, "rules.json", "/rate"))],
            artifacts: new Dictionary<string, CheckedFile>
            {
                ["A.cs"] = new(new(ArtifactState.Present, "namespace N; class A { public void Run(Type id) {} }"),
                    new(ArtifactState.Present, "namespace N; class A { public void Run(Type /* note */ id) {} }")),
                ["rules.json"] = new(new(ArtifactState.Present, """{"rate":1}"""),
                    new(ArtifactState.Present, """{"rate":1.00}"""))
            });
        Assert.Empty(findings);
    }

    private static IReadOnlyList<IntentFinding> Evaluate(IntentDefinition? intent, ChangedPath[] files,
        PolicyRule[]? rules = null, PinnedOverride[]? overrides = null, Dictionary<string, CheckedFile>? artifacts = null,
        Dictionary<TestSelector, TestProof>? tests = null) =>
        Evaluator.Evaluate(new IntentEvaluation(new IntentWork("base", "target", "head", files, true, null),
            new IntentInputs(intent is null ? null : Guid.NewGuid(), 1, false, intent, rules ?? [], overrides ?? []),
            artifacts ?? [], tests ?? []));
}
