using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using DevShield.Application;
using DevShield.Infrastructure.GitHub;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;

namespace DevShield.IntegrationTests;

public sealed class GitHubGatewayTests
{
    [Fact]
    public async Task SignsAppJwtAndCachesInstallationTokenAcrossBoundedRepositoryPages()
    {
        using var rsa = RSA.Create(2048);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var requests = new ProviderHandler(rsa);
        var gateway = new GitHubGateway(new ClientFactory(requests), Config(rsa), cache, TimeProvider.System);

        var uri = new Uri(gateway.AuthorizationUrl("fixture", "verifier"));
        var oauth = QueryHelpers.ParseQuery(uri.Query);
        Assert.Equal("S256", oauth["code_challenge_method"]);
        Assert.Equal(43, oauth["code_challenge"].ToString().Length);
        Assert.Equal("fixture", oauth["state"]);

        var first = await gateway.RepositoriesAsync(201, default);
        var second = await gateway.RepositoriesAsync(201, default);

        Assert.Equal([301L, 302L], first.Select(row => row.Id));
        Assert.Equal(first, second);
        Assert.Equal(1, requests.TokenRequests);
        Assert.Equal(4, requests.RepositoryRequests);
        gateway.Invalidate(201);
        await gateway.RepositoriesAsync(201, default);
        Assert.Equal(2, requests.TokenRequests);
        var pull = Assert.Single(await gateway.OpenPullsAsync(201, 301, default));
        Assert.Equal(42, pull.Number);
        Assert.Equal("main", pull.BaseBranch);
    }

    [Fact]
    public async Task ClaimUsesAppCredentialsAndReturnsOnlyActiveInstallationsOfTheConfiguredApp()
    {
        using var rsa = RSA.Create(2048);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var gateway = new GitHubGateway(new ClientFactory(new ProviderHandler(rsa)), Config(rsa), cache, TimeProvider.System);
        var url = new Uri(gateway.ClaimAuthorizationUrl("state", "verifier"));
        Assert.Equal("claim-fixture", QueryHelpers.ParseQuery(url.Query)["client_id"]);
        var choices = await gateway.AccessibleInstallationsAsync("user-fixture", default);
        Assert.Equal([201L, 202L], choices.Select(choice => choice.Id));
    }

    [Theory]
    [InlineData("incorrect_client_credentials", GitHubExchangeFailure.Credentials)]
    [InlineData("bad_verification_code", GitHubExchangeFailure.Code)]
    [InlineData("redirect_uri_mismatch", GitHubExchangeFailure.Callback)]
    [InlineData("unverified_user_email", GitHubExchangeFailure.Email)]
    [InlineData("untrusted-provider-message", GitHubExchangeFailure.Unknown)]
    public async Task ClaimClassifiesOAuthErrorsWithoutEchoingProviderText(string error, GitHubExchangeFailure expected)
    {
        using var rsa = RSA.Create(2048);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var gateway = new GitHubGateway(new ClientFactory(new ExchangeHandler(error)), Config(rsa), cache, TimeProvider.System);
        var failure = await Assert.ThrowsAsync<GitHubExchangeException>(() =>
            gateway.ExchangeClaimAsync("test-code", "verifier", default));
        Assert.Equal(expected, failure.Failure);
        Assert.DoesNotContain("untrusted", failure.ToString());
    }

    private sealed class ExchangeHandler(string error) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://github.com/login/oauth/access_token", request.RequestUri!.AbsoluteUri);
            var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(token));
            Assert.Equal("claim-fixture", form["client_id"]);
            Assert.Equal("fixture-only", form["client_secret"]);
            Assert.Equal("https://devshield.test/api/v1/auth/github/callback", form["redirect_uri"]);
            Assert.Equal("verifier", form["code_verifier"]);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { error, error_description = "untrusted text" })
            };
        }
    }

    [Fact]
    public void ClaimIdentifiesMissingAppSecretBeforeRedirecting()
    {
        using var rsa = RSA.Create(2048);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var config = Config(rsa);
        config["GitHub:AppClientSecret"] = null;
        var gateway = new GitHubGateway(new ClientFactory(new ProviderHandler(rsa)), config, cache, TimeProvider.System);

        var error = Assert.Throws<MissingGitHubSettingException>(() => gateway.ClaimAuthorizationUrl("state", "verifier"));
        Assert.Equal("Configure the backend setting GitHub:AppClientSecret.", error.Message);
    }

    [Fact]
    public async Task RateLimitedProviderHonorsCooldownWithoutCallingGitHubAgain()
    {
        using var rsa = RSA.Create(2048);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var handler = new ProviderHandler(rsa) { RateLimited = true };
        var gateway = new GitHubGateway(new ClientFactory(handler), Config(rsa), cache, TimeProvider.System);
        var limited = await Assert.ThrowsAsync<GitHubUnavailableException>(() => gateway.RepositoriesAsync(201, default));
        Assert.Equal(TimeSpan.FromSeconds(120), limited.RetryAfter);
        await Assert.ThrowsAsync<GitHubUnavailableException>(() => gateway.RepositoriesAsync(201, default));
        Assert.Equal(1, handler.TokenRequests);
    }

    private static IConfiguration Config(RSA rsa) => new ConfigurationBuilder().AddInMemoryCollection(
        new Dictionary<string, string?>
        {
            ["GitHub:PublicOrigin"] = "https://devshield.test",
            ["GitHub:AppId"] = "5",
            ["GitHub:ClientId"] = "fixture",
            ["GitHub:AppClientId"] = "claim-fixture",
            ["GitHub:AppClientSecret"] = "fixture-only",
            ["GitHub:PrivateKey"] = rsa.ExportPkcs8PrivateKeyPem()
        }).Build();

    private sealed class ClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class ProviderHandler(RSA rsa) : HttpMessageHandler
    {
        public int TokenRequests { get; private set; }
        public int RepositoryRequests { get; private set; }
        public bool RateLimited { get; init; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("api.github.com", request.RequestUri!.Host);
            var token = request.Headers.Authorization!.Parameter!;
            if (request.RequestUri.AbsolutePath == "/user/installations")
            {
                Assert.Equal("user-fixture", token);
                var first = QueryHelpers.ParseQuery(request.RequestUri.Query)["page"] == "1";
                var account = new { id = 101, login = "dev", type = "User" };
                var pageResponse = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new { installations = new[]{
                        new { id = first ? 201 : 202, app_id = 5, account, suspended_at = (DateTimeOffset?)null },
                        new { id = 300, app_id = 9, account, suspended_at = (DateTimeOffset?)null },
                        new { id = 301, app_id = 5, account, suspended_at = (DateTimeOffset?)DateTimeOffset.UtcNow }
                    } })
                };
                if (first) pageResponse.Headers.Add("Link", """<https://api.github.com/user/installations?page=2>; rel="next" """);
                return Task.FromResult(pageResponse);
            }
            if (request.RequestUri.AbsolutePath.EndsWith("/access_tokens", StringComparison.Ordinal))
            {
                TokenRequests++;
                var parts = token.Split('.');
                Assert.Equal(3, parts.Length);
                using (var payload = System.Text.Json.JsonDocument.Parse(WebEncoders.Base64UrlDecode(parts[1])))
                {
                    Assert.Equal(5, payload.RootElement.GetProperty("iss").GetInt64());
                }
                Assert.True(rsa.VerifyData(Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"),
                    WebEncoders.Base64UrlDecode(parts[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
                if (RateLimited)
                {
                    var limited = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                    limited.Headers.RetryAfter = new(TimeSpan.FromSeconds(120));
                    return Task.FromResult(limited);
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created)
                {
                    Content = JsonContent.Create(new { token = "fixture-installation",
                        expires_at = DateTimeOffset.UtcNow.AddHours(1) })
                });
            }

            Assert.Equal("fixture-installation", token);
            if (request.RequestUri.AbsolutePath == "/repositories/301/pulls")
            {
                Assert.Contains("state=open", request.RequestUri.Query);
                var branch = new { sha = new string('a', 40), @ref = "main", repo = new { id = 301 } };
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new[] { new { number = 42, title = "Example", state = "open",
                        @base = branch, head = branch, draft = false } })
                });
            }
            RepositoryRequests++;
            var page = QueryHelpers.ParseQuery(request.RequestUri.Query)["page"] == "1" ? 1 : 2;
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    repositories = new[] { new { id = 300 + page, full_name = $"fixture/{page}",
                        default_branch = "main", @private = true } }
                })
            };
            if (page == 1)
            {
                response.Headers.Add("Link", """<https://example.invalid/untrusted-target>; rel="next" """);
            }

            return Task.FromResult(response);
        }
    }
}
