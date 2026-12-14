using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using DevShield.Application.IntentLock;
using DevShield.Domain;
using DevShield.Infrastructure.GitHub;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;

namespace DevShield.IntegrationTests;

public sealed class GitHubIntentSourceTests
{
    [Theory]
    [InlineData("GitHub Actions", "cancelled", "cancelled")]
    [InlineData("GitHub Actions", "pending", "pending")]
    [InlineData("GitHub Actions", "failure", "fail")]
    [InlineData("GitHub Actions", "success", "pass")]
    [InlineData("Custom runners", "success", "unknown")]
    public async Task RequiresPinnedComparisonTrustedRecipeAndHostedExactHeadJob(
        string runnerGroup, string conclusion, string expected)
    {
        using var rsa = RSA.Create(2048);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var provider = new FakeGitHub(runnerGroup, conclusion);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["GitHub:AppId"] = "5", ["GitHub:ClientId"] = "fixture",
            ["GitHub:PrivateKey"] = rsa.ExportPkcs8PrivateKeyPem()
        }).Build();
        var gateway = new GitHubGateway(new Factory(provider), config, cache, TimeProvider.System);
        var work = await gateway.CompareAsync(101, 201, "fixture/checkout", 5, FakeGitHub.Base, FakeGitHub.Head,
            "main", default);
        Assert.True(work.Complete);
        Assert.Equal(FakeGitHub.MergeBase, work.MergeBaseSha);
        var rename = Assert.Single(work.Files);
        Assert.Equal("renamed", rename.Status);
        Assert.Equal("old.cs", rename.PreviousPath);
        Assert.NotNull(rename.Patch);

        var selector = new TestSelector(301, ".github/workflows/check.yml",
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(FakeGitHub.Recipe))), "Verify");
        var inputs = new IntentInputs(null, 1, false, null,
            [new PolicyRule("test", new IntentRuleSpec(ProtectionRuleType.RequiredRegressionTest, Test: selector))], []);
        var result = await gateway.FetchEvidenceAsync(101, 201, "fixture/checkout", work, inputs, default);
        Assert.Equal(expected, result.Tests[selector].Status);
        Assert.Equal(401, result.Tests[selector].RunId);
        Assert.Equal(2, result.Tests[selector].Attempt);
        Assert.Equal(2, provider.ScopedTokenRequests);
        var tampered = await gateway.FetchEvidenceAsync(101, 201, "fixture/checkout", work with
        {
            Files = [new(".github/workflows/check.yml", null, "modified", null)]
        }, inputs, default);
        Assert.Equal("untrusted", tampered.Tests[selector].Status);
        var unrelated = await gateway.FetchEvidenceAsync(101, 201, "fixture/checkout", work with
        {
            HeadBranch = "different"
        }, inputs, default);
        Assert.Equal("unknown", unrelated.Tests[selector].Status);
    }

    [Fact]
    public async Task DiscoveryReadsPinnedFilesOperationsAndRecipeAndRejectsATamperedHash()
    {
        using var rsa = RSA.Create(2048);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var provider = new FakeGitHub("GitHub Actions", "success");
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["GitHub:AppId"] = "5", ["GitHub:PrivateKey"] = rsa.ExportPkcs8PrivateKeyPem()
        }).Build();
        var gateway = new GitHubGateway(new Factory(provider), config, cache, TimeProvider.System);
        var repo = new IntentRepository(101, 201, "fixture/checkout");
        var options = await gateway.OptionsAsync(repo, default);
        Assert.Equal("main", options.DefaultBranch);
        Assert.Equal("feature", Assert.Single(options.Pulls).SourceBranch);
        Assert.Equal("dev", options.Pulls[0].Author);
        Assert.Equal(301, Assert.Single(options.Workflows).Id);
        var tree = await gateway.TreeAsync(repo, "main", default);
        Assert.Contains("src/Feature.cs", tree.Files);
        Assert.Equal(new ContractOption("openapi.yaml", "GET", "/example"), Assert.Single(tree.Contracts));
        var baseline = await gateway.WorkflowAsync(repo, "main", 301, default);
        Assert.Equal("Verify", Assert.Single(baseline.Jobs));
        Assert.Equal("report", Assert.Single(baseline.ArtifactPrefixes));
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(FakeGitHub.Recipe))), baseline.RecipeSha256);
        var test = new TestSelector(301, options.Workflows[0].Path, baseline.RecipeSha256, "Verify");
        await gateway.ValidateBaselineAsync(repo, FakeGitHub.Base, new(["src/**"], RequiredTests: [test]), default);
        await Assert.ThrowsAsync<IntentConflictException>(() => gateway.ValidateBaselineAsync(repo, FakeGitHub.Base,
            new(["src/**"], RequiredTests: [test with { RecipeSha256 = new string('0', 64) }]), default));
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class FakeGitHub(string runnerGroup, string conclusion) : HttpMessageHandler
    {
        public static readonly string Base = new('a', 40);
        public static readonly string Head = new('b', 40);
        public static readonly string MergeBase = new('c', 40);
        public const string Recipe = "name: fixture\njobs:\n  test:\n    steps:\n      - run: dotnet test\n";
        private static readonly string Root = new('d', 40);
        private static readonly string Directory = new('e', 40);
        private static readonly string Workflows = new('f', 40);
        private static readonly string Blob = new('1', 40);
        public int ScopedTokenRequests { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("api.github.com", request.RequestUri!.Host);
            var path = request.RequestUri.AbsolutePath;
            if (path == "/app/installations/101/access_tokens")
            {
                ScopedTokenRequests++;
                Assert.Contains("\"repository_ids\":[201]", await request.Content!.ReadAsStringAsync(cancellationToken));
                return Reply(new { token = "provider-fixture", expires_at = DateTimeOffset.UtcNow.AddHours(1) });
            }

            Assert.Equal("provider-fixture", request.Headers.Authorization?.Parameter);
            const string root = "/repos/fixture/checkout/";
            const string yaml = "openapi: 3.0.3\npaths:\n  /example:\n    get: {}\n";
            var contract = new string('2', 40);
            var workflow = new { id = 301, path = ".github/workflows/check.yml", state = "active", name = "CI" };
            return path switch
            {
                "/repositories/201" => Reply(new { id = 201, full_name = "fixture/checkout", default_branch = "main" }),
                "/repositories/201/pulls" => Reply(new[] { new { number = 5, title = "Feature", state = "open",
                    user = new { login = "dev" }, @base = new { sha = Base, @ref = "main", repo = new {id = 201} },
                    head = new { sha = Head, @ref = "feature", repo = new { id = 201 } } } }),
                root + "branches" => Reply(new[] { new { name = "main" } }),
                root + "actions/workflows" => Reply(new { workflows = new[] { workflow } }),
                root + "actions/workflows/301" => Reply(workflow),
                root + "git/ref/heads/main" => Reply(new { @object = new { sha = Base } }),
                root + "actions/runs/401/artifacts" => Reply(new { artifacts = new[] { new {
                    name = "report-2", digest = "sample", size_in_bytes = 50,
                    workflow_run = new { id = 401, repository_id = 201, head_repository_id = 201, head_sha = Head } } } }),
                var value when value == root + $"git/blobs/{contract}" => Reply(new { sha = contract, encoding = "base64",
                    size = yaml.Length, content = Convert.ToBase64String(Encoding.UTF8.GetBytes(yaml)) }),
                root + "pulls/5" => Reply(new { number = 5, state = "open", draft = false, changed_files = 1,
                    @base = new { sha = Base, @ref = "main" }, head = new { sha = Head, @ref = "feature", repo = new { id = 201 } } }),
                var value when value == root + $"compare/{Base}...{Head}" => Reply(new
                    {
                        merge_base_commit = new { sha = MergeBase },
                        files = new[] { new { filename = "new.cs", previous_filename = "old.cs", status = "renamed",
                            patch = "@@ -1 +1 @@\n+change" } }
                    }),
                var value when value == root + $"git/commits/{Base}" || value == root + $"git/commits/{Head}" =>
                    Reply(new { tree = new { sha = Root } }),
                var value when value == root + $"git/trees/{Root}" => Reply(new { truncated = false,
                    tree = new[] { new { path = ".github", type = "tree", mode = "040000", sha = Directory, size = 0 },
                        new { path = "openapi.yaml", type = "blob", mode = "100644", sha = contract, size = yaml.Length },
                        new { path = "src/Feature.cs", type = "blob", mode = "100644", sha = Blob, size = 22 } } }),
                var value when value == root + $"git/trees/{Directory}" => Reply(Tree("workflows", "tree", Workflows)),
                var value when value == root + $"git/trees/{Workflows}" => Reply(Tree("check.yml", "blob", Blob)),
                var value when value == root + $"git/blobs/{Blob}" => Reply(new
                {
                    sha = Blob, encoding = "base64", size = Recipe.Length,
                    content = Convert.ToBase64String(Encoding.UTF8.GetBytes(Recipe))
                }),
                root + "actions/workflows/301/runs" => Reply(new { workflow_runs = new[]
                    {
                        new { id = 401, path = ".github/workflows/check.yml", @event = "push", status = conclusion == "pending" ? "in_progress" : "completed",
                            workflow_id = 301, head_sha = Head, head_branch = "feature", conclusion, repository = new { id = 201 }, head_repository = new { id = 201 }, run_attempt = 2,
                            updated_at = DateTimeOffset.UtcNow }
                    } }),
                root + "actions/runs/401/attempts/2/jobs" => Reply(new { jobs = new[]
                    {
                        new { id = 501, name = "Verify", status = "completed", conclusion, labels = new[] { "ubuntu-latest" },
                            head_sha = Head, runner_group_name = runnerGroup }
                    } }),
                _ => throw new InvalidOperationException("Unexpected fixture API request.")
            };
        }

        private static object Tree(string path, string kind, string sha) => new
        {
            truncated = false, tree = new[] { new { path, mode = kind == "blob" ? "100644" : "040000", type = kind, sha,
                size = Recipe.Length } }
        };

        private static HttpResponseMessage Reply(object value) =>
            new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
