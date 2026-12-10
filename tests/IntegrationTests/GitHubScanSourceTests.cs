using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using DevShield.Application.Scanning;
using DevShield.Infrastructure.GitHub;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;

namespace DevShield.IntegrationTests;

public sealed class GitHubScanSourceTests
{
    [Fact]
    public async Task RecoversTruncatedTreeUsingPinnedSubtreesAndSkipsSensitiveAndOversizedBlobs()
    {
        using var rsa = RSA.Create(2048);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var handler = new GitFixture();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["GitHub:AppId"] = "5", ["GitHub:ClientId"] = "fixture",
            ["GitHub:PrivateKey"] = rsa.ExportPkcs8PrivateKeyPem()
        }).Build();
        var gateway = new GitHubGateway(new Factory(handler), configuration, cache, TimeProvider.System);

        var pin = await gateway.PinAsync(201, 301, default);
        Assert.Equal(GitFixture.Commit, pin.CommitSha);
        Assert.Equal("feature/sample", pin.Branch);
        var snapshot = await gateway.ReadAsync(201, pin, new ScanLimits { MaxFileBytes = 50 }, default);

        var item = Assert.Single(snapshot.Files);
        Assert.Equal("src/Unit.cs", item.Path);
        Assert.Equal("class Unit {}", item.Text);
        Assert.Contains("file-size-limit", snapshot.Limitations);
        Assert.Equal(2, handler.ScopedTokenRequests);
        Assert.Equal(1, handler.BlobRequests);
        Assert.Equal(3, handler.TreeRequests);
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class GitFixture : HttpMessageHandler
    {
        public const string Commit = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        private const string Root = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        private const string Src = "cccccccccccccccccccccccccccccccccccccccc";
        private const string Excluded = "dddddddddddddddddddddddddddddddddddddddd";
        private const string Blob = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee";
        private const string Prefix = "/repos/fixture/shop/git/";
        public int ScopedTokenRequests { get; private set; }
        public int TreeRequests { get; private set; }
        public int BlobRequests { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            Assert.Equal("api.github.com", uri.Host);
            var path = uri.AbsolutePath;
            if (path == "/app/installations/201/access_tokens")
            {
                ScopedTokenRequests++;
                var body = await request.Content!.ReadAsStringAsync(cancellationToken);
                Assert.Contains("\"repository_ids\":[301]", body);
                Assert.Contains("\"contents\":\"read\"", body);
                return Reply(new { token = "fixture", expires_at = DateTimeOffset.UtcNow.AddHours(1) });
            }

            Assert.Equal("fixture", request.Headers.Authorization?.Parameter);
            if (path == "/repositories/301")
            {
                return Reply(new { id = 301, name = "shop", owner = new { login = "fixture" },
                    default_branch = "feature/sample", size = 10 });
            }

            if (path == Prefix + "ref/heads/feature/sample")
            {
                return Reply(new { @object = new { sha = Commit } });
            }

            if (path == Prefix + "commits/" + Commit)
            {
                return Reply(new { tree = new { sha = Root } });
            }

            if (path == Prefix + "trees/" + Root && uri.Query == "?recursive=1")
            {
                TreeRequests++;
                return Reply(new { truncated = true, tree = Array.Empty<object>() });
            }

            if (path == Prefix + "trees/" + Root)
            {
                TreeRequests++;
                return Reply(new { truncated = false, tree = new[]
                    {
                        new { path = "src", mode = "040000", type = "tree", sha = Src },
                        new { path = "node_modules", mode = "040000", type = "tree", sha = Excluded }
                    } });
            }

            if (path == Prefix + "trees/" + Src)
            {
                TreeRequests++;
                return Reply(new { truncated = false, tree = new[]
                    {
                        new { path = "Unit.cs", mode = "100644", type = "blob", sha = Blob, size = 13 },
                        new { path = "Large.ts", mode = "100644", type = "blob", sha = Excluded, size = 1000 },
                        new { path = ".env.cs", mode = "100644", type = "blob", sha = Excluded, size = 13 },
                        new { path = "Alias.cs", mode = "120000", type = "blob", sha = Excluded, size = 13 }
                    } });
            }

            if (path == Prefix + "blobs/" + Blob)
            {
                BlobRequests++;
                return Reply(new { sha = Blob, size = 13, encoding = "base64",
                    content = Convert.ToBase64String("class Unit {}"u8) });
            }

            throw new InvalidOperationException("Unexpected fixture provider request.");
        }

        private static HttpResponseMessage Reply(object value) =>
            new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
