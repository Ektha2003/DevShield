using System.Diagnostics;
using System.Text.Json;
using DevShield.Analysis.CodeRipple;
using DevShield.Analysis.IntentLock;
using DevShield.Application.CodeRipple;
using DevShield.Application.IntentLock;
using DevShield.Domain;
using Xunit.Abstractions;

namespace DevShield.UnitTests;

public sealed class ReviewScenarioFixtureTests(ITestOutputHelper output)
{
    [Fact]
    public void ControlledPullRequestScenariosProduceMeasuredResults()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "PullRequestScenarios", "scenarios.json");
        var cases = JsonSerializer.Deserialize<FixtureScenario[]>(File.ReadAllText(path),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.True(cases.Length >= 20);
        Assert.Equal(cases.Length, cases.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count());
        var timer = Stopwatch.StartNew();
        var truePositive = 0;
        var falsePositive = 0;
        var trueNegative = 0;
        var falseNegative = 0;
        var indeterminate = 0;
        var byArea = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var scenario in cases)
        {
            var detected = Detect(scenario);
            if (scenario.ExpectedFinding is not bool expected)
            {
                indeterminate++;
                Assert.False(detected, $"{scenario.Id} must remain unknown, not a confirmed/potential finding.");
                continue;
            }

            byArea[scenario.Area] = byArea.GetValueOrDefault(scenario.Area) + 1;
            if (expected && detected) truePositive++;
            else if (expected) falseNegative++;
            else if (detected) falsePositive++;
            else trueNegative++;
            Assert.True(expected == detected, $"{scenario.Id}: {scenario.Description}; expected finding={expected}, actual={detected}.");
        }

        timer.Stop();
        var determinate = truePositive + falsePositive + trueNegative + falseNegative;
        var precision = truePositive + falsePositive == 0 ? 1d : (double)truePositive / (truePositive + falsePositive);
        var recall = truePositive + falseNegative == 0 ? 1d : (double)truePositive / (truePositive + falseNegative);
        output.WriteLine($"Fixture cases={cases.Length}; determinate={determinate}; indeterminate={indeterminate}; TP={truePositive}; FP={falsePositive}; TN={trueNegative}; FN={falseNegative}; precision={precision:P2}; recall={recall:P2}; executionMs={timer.Elapsed.TotalMilliseconds:F2}");
        output.WriteLine("Determinate fixture coverage by area: " + string.Join(", ", byArea.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}={pair.Value}")));
        Assert.Equal(cases.Length, determinate + indeterminate);
    }

    private static bool Detect(FixtureScenario scenario) => scenario.Area switch
    {
        "intent" => DetectIntent(scenario),
        "openapi" => new OpenApiCompatibilityComparer().Compare(
            new RippleArtifactPair("openapi.json", "openapi.json"),
            Pair(scenario.Base ?? "", scenario.Head ?? ""), default).Any(change =>
                change.Compatibility is ApiCompatibility.Breaking or ApiCompatibility.PotentiallyBreaking),
        "migration" => new EfMigrationComparer().Compare(
            new ChangedPath("Migrations/Changes.cs", null, "modified", null),
            Pair(scenario.Base ?? "", scenario.Head ?? ""), new HashSet<string>(StringComparer.Ordinal), default).Count > 0,
        "graph" => DetectGraph(scenario),
        _ => throw new InvalidDataException($"Unknown fixture engine {scenario.Area}")
    };

    private static bool DetectIntent(FixtureScenario scenario)
    {
        var selector = new TestSelector(12, ".github/workflows/tests.yml", new string('a', 64), "Verify");
        var rules = scenario.TestStatus is null ? [] : new[]
        {
            new PolicyRule("required-test", new IntentRuleSpec(ProtectionRuleType.RequiredRegressionTest, Test: selector))
        };
        var changed = scenario.Path is null ? Array.Empty<ChangedPath>() :
            [new ChangedPath(scenario.Path, scenario.PreviousPath, scenario.Status ?? "modified", null)];
        var work = new IntentWork("base", "main", "head", changed, scenario.Complete ?? true,
            scenario.Complete == false ? "fixture-incomplete" : null);
        var intent = scenario.Allowed is null && scenario.Protected is null && scenario.TestStatus is null
            ? null : new IntentDefinition(scenario.Allowed ?? ["**"], scenario.Protected);
        var inputs = new IntentInputs(intent is null ? null : Guid.NewGuid(), 1, false, intent, rules, []);
        var tests = scenario.TestStatus is null or "missing" ? new Dictionary<TestSelector, TestProof>() :
            new Dictionary<TestSelector, TestProof> { [selector] = new TestProof(scenario.TestStatus, "Fixture proof", 41, 1, 71) };
        return new IntentEvaluator().Evaluate(new IntentEvaluation(work, inputs,
            new Dictionary<string, CheckedFile>(), tests)).Any(finding =>
                finding.Category is FindingCategory.ConfirmedViolation or FindingCategory.PotentialImpact);
    }

    private static bool DetectGraph(FixtureScenario scenario)
    {
        var provider = Guid.NewGuid();
        var consumer = scenario.CrossRepository ? Guid.NewGuid() : provider;
        var nodes = (scenario.Nodes ?? []).Select(id => new RippleNode(id,
            id == "api" ? provider : consumer, "head", "Head", "File", id, id, null)).ToArray();
        var edges = (scenario.Edges ?? []).Select(edge => new RippleEdge(edge[0], edge[1], edge[2],
            FindingConfidence.High, "Controlled fixture mapping")).ToArray();
        return RippleTraversal.Trace(nodes, edges, [scenario.Root!], 8, 100).Paths.Any(path => path.Distance > 0);
    }

    private static CheckedFile Pair(string before, string after) => new(
        new RuleArtifact(ArtifactState.Present, before), new RuleArtifact(ArtifactState.Present, after));

    private sealed record FixtureScenario(string Id, string Area, string Description, bool? ExpectedFinding,
        string? Path = null, string? PreviousPath = null, string? Status = null, string[]? Allowed = null,
        string[]? Protected = null, bool? Complete = null, string? TestStatus = null, string? Base = null,
        string? Head = null, string? Root = null, string[]? Nodes = null, string[][]? Edges = null,
        bool CrossRepository = false);
}
