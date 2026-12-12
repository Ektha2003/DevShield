using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using DevShield.Application;
using Microsoft.IdentityModel.Tokens;

namespace DevShield.IntegrationTests;

public sealed class ApiFoundationTests
{
    [Fact]
    public async Task DevelopmentProxyOriginCanRefreshButForeignOriginsAreRejected()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Development");
            host.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Database:ApplyMigrationsOnStartup"] = "false",
                    ["Hangfire:Enabled"] = "false",
                    ["GitHub:PublicOrigin"] = "https://localhost:5173"
                }));
        });

        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Origin", "https://localhost:5173");
        client.DefaultRequestHeaders.Add("X-DevShield-CSRF", "1");
        using var allowed = await client.PostAsync("/api/v1/auth/refresh", null);
        Assert.Equal(HttpStatusCode.Unauthorized, allowed.StatusCode);

        client.DefaultRequestHeaders.Remove("X-DevShield-CSRF");
        using var missingCsrf = await client.PostAsync("/api/v1/auth/refresh", null);
        Assert.Equal(HttpStatusCode.Forbidden, missingCsrf.StatusCode);

        client.DefaultRequestHeaders.Add("X-DevShield-CSRF", "1");
        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Add("Origin", "http://evil.example");
        using var rejected = await client.PostAsync("/api/v1/auth/refresh", null);
        Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);

        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Add("Origin", "http://localhost:5173");
        using var insecure = await client.PostAsync("/api/v1/auth/refresh", null);
        Assert.Equal(HttpStatusCode.Forbidden, insecure.StatusCode);
    }

    [Fact]
    public async Task GitHubLoginReturns503WhenHttpsOriginOrSessionSigningKeyIsMissing()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Development");
            host.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Database:ApplyMigrationsOnStartup"] = "false",
                    ["Hangfire:Enabled"] = "false",
                    ["GitHub:PublicOrigin"] = string.Empty,
                    ["Auth:SigningKey"] = string.Empty
                }));
        });
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/v1/auth/github");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var problem = await response.Content.ReadAsStringAsync();
        Assert.Contains("Configure the HTTPS origin and session signing key.", problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DevelopmentOpenApiDescribesTheVersionedRepositoryRoutes()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(host =>
            {
                host.UseEnvironment("Development");
                host.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                    new Dictionary<string, string?> { ["Hangfire:Enabled"] = "false", ["Database:ApplyMigrationsOnStartup"] = "false" }));
            });
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json");

        response.EnsureSuccessStatusCode();
        var document = await response.Content.ReadAsStringAsync();
        Assert.Contains("/api/v1/tenants/{workspaceId}/repositories", document);
        Assert.Contains("/api/v1/pull-requests/{id}/analyse-impact", document);
        Assert.Contains("/api/v1/analyses/{id}/dependency-graph", document);
    }

    [Fact]
    public async Task RepositoryRouteRequiresAuthenticationAndValidatesPagination()
    {
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Auth:SigningKey"] = secret,
                    ["Auth:Issuer"] = "DevShield",
                    ["Auth:Audience"] = "DevShield.Api",
                    ["Hangfire:Enabled"] = "false",
                    ["Database:ApplyMigrationsOnStartup"] = "false"
                }));
            host.ConfigureServices(services => services.AddSingleton<IGitHubSessionStore, ActiveSession>());
        });
        using var client = factory.CreateClient();
        var route = $"/api/v1/tenants/{Guid.NewGuid()}/repositories?pageSize=101";

        using var unauthorized = await client.GetAsync(route);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);

        var token = new JwtSecurityToken(
            issuer: "DevShield",
            audience: "DevShield.Api",
            claims: [new Claim("sub", Guid.NewGuid().ToString()), new Claim("sid", Guid.NewGuid().ToString())],
            expires: DateTime.UtcNow.AddMinutes(1),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(System.Text.Encoding.UTF8.GetBytes(secret)), SecurityAlgorithms.HmacSha256));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        using var invalid = await client.GetAsync(route);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal("application/problem+json", invalid.Content.Headers.ContentType?.MediaType);
        var problem = await invalid.Content.ReadFromJsonAsync<ValidationBody>();
        Assert.NotNull(problem);
        Assert.Contains("pageSize", problem.Errors.Keys);
    }

    private sealed record ValidationBody(Dictionary<string, string[]> Errors);

    private sealed class ActiveSession : IGitHubSessionStore
    {
        public Task<bool> IsActiveAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task<SessionGrant> SignInAsync(GitHubIdentity identity, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<SessionGrant?> RotateAsync(string refreshToken, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task RevokeAsync(string refreshToken, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<SignedInUser?> FindUserAsync(Guid userId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
