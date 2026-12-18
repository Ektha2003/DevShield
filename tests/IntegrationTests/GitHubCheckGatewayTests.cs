using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using DevShield.Application;
using DevShield.Application.Pipeline;
using DevShield.Infrastructure.GitHub;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;

namespace DevShield.IntegrationTests;

public sealed class GitHubCheckGatewayTests
{
    private static readonly string Head = new('b', 40);
    private const string ExternalId = "devshield:501:fixture";
    private const string Report = "https://devshield.example.com/api/v1/analyses/report";

    private static GitHubGateway CreateGateway(CheckApi http, MemoryCache cache)
    {
        using var rsa = RSA.Create(2048);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["GitHub:AppId"] = "5", ["GitHub:ClientId"] = "fixture-client",
            ["GitHub:PrivateKey"] = rsa.ExportPkcs8PrivateKeyPem()
        }).Build();
        return new GitHubGateway(new Factory(http), configuration, cache, TimeProvider.System);
    }

    [Fact]
    public async Task DoesNotReportInProgressWhenGitHubRetainsAnOldConclusion()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var http = new CheckApi { RetainConclusion = true };
        var gateway = CreateGateway(http, cache);
        var request = new PipelineCheck(101, 501, "fixture/shop", Head, ExternalId, Report, "in_progress",
            null, "Evaluating", [], 901);
        await Assert.ThrowsAsync<GitHubUnavailableException>(() => gateway.PublishAsync(request, default));
        Assert.Equal(1, http.Updates);
    }

    [Theory]
    [InlineData("devshield:501:fixture")]
    [InlineData("legacy")]
    public async Task AnUnfinishedCheckCanFollowItsSuccessorOnTheSameHead(string prior)
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var http = new CheckApi { Identity = prior == "legacy" ? $"devshield:501:{Head}" : prior };
        var gateway = CreateGateway(http, cache);
        var request = new PipelineCheck(101, 501, "fixture/shop", Head, ExternalId + ":next", Report, "in_progress",
            null, "Running", [], 901, ExternalId);
        Assert.Equal(901, await gateway.PublishAsync(request, default));
        Assert.Equal(901, await gateway.PublishAsync(request, default));
        Assert.Equal(request.ExternalId, http.Identity);
        Assert.Equal(0, http.Creates);
        Assert.Equal(1, http.Updates);
    }

    [Fact]
    public async Task ReconcilesAnAmbiguousCreateBeforeUpdatingAndDoesNotDuplicateAnnotations()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var http = new CheckApi();
        var gateway = CreateGateway(http, cache);
        var initial = new PipelineCheck(101, 501, "fixture/shop", Head, ExternalId, Report, "in_progress", null, "Running", [], null);
        await Assert.ThrowsAsync<GitHubUnavailableException>(() => gateway.PublishAsync(initial, default));
        Assert.Equal(901, await gateway.PublishAsync(initial, default));

        var final = initial with
        {
            KnownId = 901, Status = "completed", Conclusion = "failure", Summary = "Required verification failed.",
            Annotations = [new CheckAnnotation("api/CheckoutController.cs", 4, "failure", "Scope violation.")]
        };
        Assert.Equal(901, await gateway.PublishAsync(final, default));
        Assert.Equal(901, await gateway.PublishAsync(final, default));
        Assert.Equal(1, http.Creates);
        Assert.Equal(1, http.Updates);
        Assert.Equal(4, http.TokenRequests);
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class CheckApi : HttpMessageHandler
    {
        private bool created;
        private string status = "in_progress";
        private string? conclusion;
        private string summary = "Running";
        public string Identity { get; set; } = ExternalId;
        public bool RetainConclusion { get; init; }
        public int Creates { get; private set; }
        public int Updates { get; private set; }
        public int TokenRequests { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("api.github.com", request.RequestUri!.Host);
            var path = request.RequestUri.AbsolutePath;
            if (path == "/app/installations/101/access_tokens")
            {
                TokenRequests++;
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                Assert.Equal(501, body.RootElement.GetProperty("repository_ids")[0].GetInt64());
                Assert.Equal("write", body.RootElement.GetProperty("permissions").GetProperty("checks").GetString());
                Assert.Single(body.RootElement.GetProperty("permissions").EnumerateObject());
                return Response(new { token = "fixture-check", expires_at = DateTimeOffset.UtcNow.AddMinutes(30) });
            }

            Assert.Equal("fixture-check", request.Headers.Authorization!.Parameter);
            if (request.Method == HttpMethod.Get && path == $"/repos/fixture/shop/commits/{Head}/check-runs")
            {
                return Response(new { check_runs = created ? new[] { Remote() } : Array.Empty<object>() });
            }
            if (request.Method == HttpMethod.Get && path == "/repos/fixture/shop/check-runs/901")
            {
                return Response(Remote());
            }

            using var payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var root = payload.RootElement;
            Assert.Equal("DevShield", root.GetProperty("name").GetString());
            Assert.Equal(Report, root.GetProperty("details_url").GetString());
            if (request.Method == HttpMethod.Post && path == "/repos/fixture/shop/check-runs")
            {
                Creates++;
                created = true;
                Assert.Equal(Head, root.GetProperty("head_sha").GetString());
                Assert.False(root.TryGetProperty("conclusion", out _));
                return new HttpResponseMessage(HttpStatusCode.BadGateway);
            }

            Assert.Equal(HttpMethod.Patch, request.Method);
            Assert.Equal("/repos/fixture/shop/check-runs/901", path);
            Updates++;
            Identity = root.GetProperty("external_id").GetString()!;
            if (RetainConclusion)
            {
                status = "completed";
                conclusion = "neutral";
                return Response(Remote());
            }
            status = root.GetProperty("status").GetString()!;
            if (status == "in_progress") return Response(Remote());
            conclusion = root.GetProperty("conclusion").GetString();
            var output = root.GetProperty("output");
            summary = output.GetProperty("summary").GetString()!;
            var annotation = output.GetProperty("annotations")[0];
            Assert.Equal("api/CheckoutController.cs", annotation.GetProperty("path").GetString());
            Assert.Equal(4, annotation.GetProperty("start_line").GetInt32());
            return Response(Remote());
        }

        private object Remote() => new
        {
            id = 901, name = "DevShield", status, conclusion, head_sha = Head, external_id = Identity, details_url = Report,
            app = new { id = 5, login = "devshield", type = "App" }, output = new { summary }
        };

        private static HttpResponseMessage Response(object value) =>
            new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
