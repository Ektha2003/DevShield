using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DevShield.Application;
using DevShield.Application.IntentLock;
using DevShield.Application.Pipeline;
using DevShield.Domain;
using DevShield.Infrastructure;
using DevShield.Infrastructure.GitHub;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;

namespace DevShield.IntegrationTests;

public sealed class GitHubFlowTests
{
    private const string Origin = "https://devshield.test";
    private const string Prefix = "/api/v1";
    private static readonly string SigningKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private const string WebhookSecret = "local-webhook-test-fixture";
    private static readonly JsonSerializerOptions ResponseJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [PostgreSqlFact]
    public async Task OAuthConsumesStateOnceAndRefreshReuseRevokesTheSession()
    {
        var connection = await CreateDatabaseAsync();
        var gateway = new FakeGitHub();
        await using var factory = CreateFactory(connection, gateway);
        using var client = Client(factory);
        var login = await BeginLoginAsync(client);

        using var invalid = await client.GetAsync($"{Prefix}/auth/github/callback?code=test&state=invalid");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(0, gateway.Exchanges);

        using var success = await client.GetAsync($"{Prefix}/auth/github/callback?code=test&state={login}");
        Assert.Equal(HttpStatusCode.Redirect, success.StatusCode);
        Assert.Equal("/app", success.Headers.Location!.OriginalString);
        var firstRefresh = Cookie(success, "__Host-devshield-refresh");
        Assert.Contains("httponly", firstRefresh, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", firstRefresh, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", firstRefresh, StringComparison.OrdinalIgnoreCase);
        var firstAccess = Value(Cookie(success, "__Host-devshield-access"));
        using var replay = await client.GetAsync($"{Prefix}/auth/github/callback?code=test&state={login}");
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        Assert.Equal(1, gateway.Exchanges);

        var who = await client.GetFromJsonAsync<SignedInUser>($"{Prefix}/auth/me", ResponseJson);
        Assert.NotNull(who);
        Assert.Equal(WorkspaceRole.Owner, Assert.Single(who.Workspaces).Role);
        using var expired = Client(factory, handleCookies: false);
        var session = new JwtSecurityTokenHandler().ReadJwtToken(firstAccess).Claims.Single(claim => claim.Type == "sid");
        var expiredToken = new JwtSecurityToken("DevShield", "DevShield.Api",
            [new Claim("sub", who.Id.ToString()), session], DateTime.UtcNow.AddMinutes(-10), DateTime.UtcNow.AddMinutes(-5),
            new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey)), SecurityAlgorithms.HmacSha256));
        expired.DefaultRequestHeaders.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(expiredToken));
        Assert.Equal(HttpStatusCode.Unauthorized, (await expired.GetAsync($"{Prefix}/auth/me")).StatusCode);

        using var csrf = await client.PostAsync($"{Prefix}/auth/refresh", null);
        Assert.Equal(HttpStatusCode.Forbidden, csrf.StatusCode);
        AddCsrf(client);
        using var rotation = await client.PostAsync($"{Prefix}/auth/refresh", null);
        Assert.Equal(HttpStatusCode.NoContent, rotation.StatusCode);
        Assert.NotEqual(Value(firstRefresh), Value(Cookie(rotation, "__Host-devshield-refresh")));

        using var reuse = Client(factory, handleCookies: false);
        AddCsrf(reuse);
        reuse.DefaultRequestHeaders.Add("Cookie", $"__Host-devshield-refresh={Value(firstRefresh)}");
        using var denied = await reuse.PostAsync($"{Prefix}/auth/refresh", null);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync($"{Prefix}/auth/me")).StatusCode);

        await using var db = PostgreSqlFoundationTests.CreateContext(connection);
        Assert.Equal(1, await db.Workspaces.CountAsync());
        Assert.Equal(2, await db.RefreshTokens.CountAsync());
        Assert.All(await db.RefreshTokens.ToListAsync(), row => Assert.NotNull(row.RevokedAtUtc));

        await SignInAsync(client);
        using var logout = await client.PostAsync($"{Prefix}/auth/logout", null);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync($"{Prefix}/auth/me")).StatusCode);
        Assert.Equal(1, await db.Workspaces.CountAsync());
    }

    [PostgreSqlFact]
    public async Task InstallationRequiresAuthorityAndWebhookIntakeDeduplicatesAndRevokesVisibility()
    {
        var connection = await CreateDatabaseAsync();
        var gateway = new FakeGitHub { AllowedInstallation = false };
        await using var factory = CreateFactory(connection, gateway);
        using var client = Client(factory);
        await SignInAsync(client);
        AddCsrf(client);
        var who = (await client.GetFromJsonAsync<SignedInUser>($"{Prefix}/auth/me", ResponseJson))!;
        var workspace = Assert.Single(who.Workspaces).Id;
        using var denied = await BindAsync(client, workspace);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        gateway.AllowedInstallation = true;
        using var bound = await BindAsync(client, workspace);
        Assert.Equal(HttpStatusCode.Redirect, bound.StatusCode);
        Assert.Equal($"/app/repositories?workspaceId={workspace}", bound.Headers.Location!.OriginalString);
        var installations = (await client.GetFromJsonAsync<InstallationSummary[]>(
            $"{Prefix}/github/installations?workspaceId={workspace}"))!;
        var own = Assert.Single(installations);
        using var connected = await client.PostAsJsonAsync($"{Prefix}/repositories",
            new ConnectRepositoryRequest(workspace, own.Id, 301));
        connected.EnsureSuccessStatusCode();
        var repo = (await connected.Content.ReadFromJsonAsync<RepositorySummary>(ResponseJson))!;
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync($"{Prefix}/repositories/{repo.Id}?workspaceId={Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await client.GetAsync($"{Prefix}/repositories/{repo.Id}/scans?workspaceId={workspace}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync($"{Prefix}/repositories/{repo.Id}/dependencies?workspaceId={Guid.NewGuid()}")).StatusCode);

        var pullsUrl = $"{Prefix}/repositories/{repo.Id}/pull-requests";
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PostAsync($"{pullsUrl}/sync?workspaceId={Guid.NewGuid()}", null)).StatusCode);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var sync = await client.PostAsync($"{pullsUrl}/sync?workspaceId={workspace}", null);
            Assert.Equal(HttpStatusCode.NoContent, sync.StatusCode);
            var imported = await client.GetFromJsonAsync<IntentPullView[]>($"{pullsUrl}?workspaceId={workspace}");
            Assert.Equal(1, Assert.Single(imported!).Number);
        }

        const string pr = """{"action":"opened","number":1,"installation":{"id":201},"repository":{"id":301}}""";
        var delivery = Guid.NewGuid();
        using var invalid = await SendWebhookAsync(client, "pull_request", delivery, pr, valid: false);
        Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);
        using var accepted = await SendWebhookAsync(client, "pull_request", delivery, pr);
        using var duplicate = await SendWebhookAsync(client, "pull_request", delivery, pr);
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, duplicate.StatusCode);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var row = Assert.Single(await db.WebhookDeliveries.ToListAsync());
            var processor = scope.ServiceProvider.GetRequiredService<GitHubWebhookProcessor>();
            await processor.ProcessAsync(row.Id, default);
        }

        await using (var db = PostgreSqlFoundationTests.CreateContext(connection))
        {
            Assert.Equal(AnalysisStatus.Queued, (await db.AnalysisRuns.SingleAsync()).Status);
            Assert.Empty(await db.AnalysisFindings.ToListAsync());
        }

        const string workflow = """
            {"action":"completed","installation":{"id":201},"repository":{"id":301},"workflow_run":{
            "id":450,"workflow_id":12,"run_attempt":1,"head_sha":"head-fixture","status":"completed",
            "conclusion":"success","updated_at":"2026-12-09T00:00:00Z"}}
            """;
        using var repeatedPr = await SendWebhookAsync(client, "pull_request", Guid.NewGuid(), pr);
        Assert.Equal(HttpStatusCode.Accepted, repeatedPr.StatusCode);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var row = await db.WebhookDeliveries.SingleAsync(item => item.ProcessedAtUtc == null);
            await scope.ServiceProvider.GetRequiredService<GitHubWebhookProcessor>().ProcessAsync(row.Id, default);
            Assert.Single(await db.AnalysisRuns.ToListAsync());
        }

        using var observed = await SendWebhookAsync(client, "workflow_run", Guid.NewGuid(), workflow);
        Assert.Equal(HttpStatusCode.Accepted, observed.StatusCode);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var row = await db.WebhookDeliveries.SingleAsync(item => item.EventType == "workflow_run");
            await scope.ServiceProvider.GetRequiredService<GitHubWebhookProcessor>().ProcessAsync(row.Id, default);
            Assert.Equal("success", (await db.Set<WorkflowRunObservation>().SingleAsync()).Conclusion);
            Assert.Empty(await db.RegressionTestRuns.ToListAsync());
        }

        const string removed = """{"action":"deleted","installation":{"id":201}}""";
        var pulls = (await client.GetFromJsonAsync<IntentPullView[]>(
            $"{Prefix}/repositories/{repo.Id}/pull-requests?workspaceId={workspace}", ResponseJson))!;
        var projected = Assert.Single(pulls);
        var details = (await client.GetFromJsonAsync<PullDetails>(
            $"{Prefix}/pull-requests/{projected.Id}?workspaceId={workspace}", ResponseJson))!;
        var run = (await client.GetFromJsonAsync<PipelineReport>(
            $"{Prefix}/analyses/{details.ActiveAnalysisId}?workspaceId={workspace}", ResponseJson))!;
        Assert.Equal(AnalysisStatus.Queued, run.Status);
        Assert.Equal(run.Id, Assert.Single((await client.GetFromJsonAsync<Page<PipelineReport>>(
            $"{Prefix}/analyses?workspaceId={workspace}", ResponseJson))!.Items).Id);
        Assert.Equal(1, (await client.GetFromJsonAsync<DashboardSummary>(
            $"{Prefix}/dashboard/summary?workspaceId={workspace}", ResponseJson))!.Queued);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(
            $"{Prefix}/analyses/{run.Id}/findings?workspaceId={Guid.NewGuid()}")).StatusCode);
        using var draft = await client.PostAsJsonAsync($"{Prefix}/repositories/{repo.Id}/intents?workspaceId={workspace}",
            new WriteIntent("Checkout", "Fix discount logic", "main", new IntentDefinition(["src/**"]), projected.Id),
            ResponseJson);
        draft.EnsureSuccessStatusCode();
        var intent = (await draft.Content.ReadFromJsonAsync<IntentView>(ResponseJson))!;
        Assert.Equal(IntentStatus.Draft, intent.Status);
        using var approve = await client.PostAsync($"{Prefix}/intents/{intent.Id}/activate?workspaceId={workspace}", null);
        approve.EnsureSuccessStatusCode();
        Assert.Equal(IntentStatus.Active, (await approve.Content.ReadFromJsonAsync<IntentView>(ResponseJson))!.Status);

        using var revoke = await SendWebhookAsync(client, "installation", Guid.NewGuid(), removed);
        Assert.Equal(HttpStatusCode.Accepted, revoke.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync($"{Prefix}/repositories/{repo.Id}?workspaceId={workspace}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync($"{Prefix}/github/installations/{own.Id}/repositories?workspaceId={workspace}")).StatusCode);
    }

    private static WebApplicationFactory<Program> CreateFactory(string connection, FakeGitHub github) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["GitHub:PublicOrigin"] = Origin, ["GitHub:WebhookSecret"] = WebhookSecret,
                ["Auth:SigningKey"] = SigningKey,
                ["Hangfire:Enabled"] = "false",
                ["Database:ApplyMigrationsOnStartup"] = "false"
            }));
            host.ConfigureServices(services =>
            {
                services.RemoveAll<ApplicationDbContext>();
                services.AddScoped(_ => PostgreSqlFoundationTests.CreateContext(connection));
                services.RemoveAll<IGitHubGateway>();
                services.AddSingleton<IGitHubGateway>(github);
            });
        });

    private static async Task<string> CreateDatabaseAsync()
    {
        var connection = await PostgreSqlFoundationTests.CreateIsolatedSchemaAsync();
        await using var db = PostgreSqlFoundationTests.CreateContext(connection);
        await db.Database.MigrateAsync();
        return connection;
    }

    private static HttpClient Client(WebApplicationFactory<Program> factory, bool handleCookies = true) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri(Origin), AllowAutoRedirect = false, HandleCookies = handleCookies
        });

    private static async Task<string> BeginLoginAsync(HttpClient client)
    {
        using var start = await client.GetAsync($"{Prefix}/auth/github");
        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        return QueryHelpers.ParseQuery(start.Headers.Location!.Query)["state"].ToString();
    }

    private static async Task SignInAsync(HttpClient client)
    {
        var state = await BeginLoginAsync(client);
        using var login = await client.GetAsync($"{Prefix}/auth/github/callback?code=test&state={state}");
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
    }

    private static async Task<HttpResponseMessage> BindAsync(HttpClient client, Guid workspaceId)
    {
        var link = (await client.GetFromJsonAsync<InstallLink>(
            $"{Prefix}/github/install-url?workspaceId={workspaceId}"))!;
        var initial = QueryHelpers.ParseQuery(new Uri(link.Url).Query)["state"];
        using var setup = await client.GetAsync($"{Prefix}/github/setup?installation_id=201&state={initial}");
        Assert.Equal(HttpStatusCode.Redirect, setup.StatusCode);
        var state = QueryHelpers.ParseQuery(setup.Headers.Location!.Query)["state"];
        return await client.GetAsync($"{Prefix}/auth/github/callback?code=test&state={state}");
    }

    private static Task<HttpResponseMessage> SendWebhookAsync(HttpClient client, string eventType, Guid delivery,
        string body, bool valid = true)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var signature = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(
            valid ? WebhookSecret : "invalid-fixture"), bytes));
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/webhooks/github") { Content = new ByteArrayContent(bytes) };
        request.Headers.Add("X-GitHub-Delivery", delivery.ToString());
        request.Headers.Add("X-GitHub-Event", eventType);
        request.Headers.Add("X-Hub-Signature-256", $"sha256={signature}");
        return client.SendAsync(request);
    }

    private static string Cookie(HttpResponseMessage response, string name) =>
        response.Headers.GetValues("Set-Cookie").Single(item => item.StartsWith(name + "=", StringComparison.Ordinal));

    private static string Value(string cookie) => cookie.Split(';')[0].Split('=', 2)[1];

    private static void AddCsrf(HttpClient client)
    {
        client.DefaultRequestHeaders.Add("Origin", Origin);
        client.DefaultRequestHeaders.Add("X-DevShield-CSRF", "1");
    }

    private sealed record InstallLink(string Url);

    private sealed class FakeGitHub : IGitHubGateway
    {
        private string? verifier;
        public int Exchanges { get; private set; }
        public bool AllowedInstallation { get; set; } = true;
        public string AuthorizationUrl(string state, string verifier)
        {
            this.verifier = verifier;
            return $"https://github.com/login/oauth/authorize?state={state}";
        }

        public string InstallationUrl(string state) => $"https://github.com/apps/devshield-fixture/installations/new?state={state}";

        public Task<string?> ExchangeAsync(string code, string verifier, CancellationToken cancellationToken)
        {
            Assert.Equal(this.verifier, verifier);
            Exchanges++;
            return Task.FromResult<string?>("mock-provider-access");
        }

        public Task<GitHubIdentity> IdentityAsync(string token, CancellationToken cancellationToken) =>
            Task.FromResult(new GitHubIdentity(101, "developer", "Developer"));

        public Task<GitHubInstallationInfo?> InstallationAsync(long id, CancellationToken cancellationToken) =>
            Task.FromResult<GitHubInstallationInfo?>(id == 201 ? new(id, 1, 101, "developer", "User", null) : null);

        public Task<bool> CanAdministerAsync(string token, GitHubIdentity user, GitHubInstallationInfo installation,
            CancellationToken cancellationToken) => Task.FromResult(AllowedInstallation && installation.AccountId == user.Id);

        public Task<IReadOnlyList<GitHubRepositoryInfo>> RepositoriesAsync(long installationId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<GitHubRepositoryInfo>>([new(301, "developer/example", "main", true)]);

        public async Task<IReadOnlyList<GitHubPullInfo>> OpenPullsAsync(long installation, long repository,
            string fullName, CancellationToken token)
        {
            var pull = await PullAsync(installation, fullName, 1, token);
            return [pull, pull with { Number = 2, Draft = true }, pull with { Number = 3, HeadRepositoryId = 999 }];
        }

        public Task<GitHubPullInfo> PullAsync(long installationId, string fullName, int number,
            CancellationToken cancellationToken) =>
            Task.FromResult(new GitHubPullInfo(number, "Mock PR", "open", 301, "base-fixture", "head-fixture", "main"));

        public void Invalidate(long installationId) { }
    }
}
