using System.Text.Json;
using System.Threading.RateLimiting;
using DevShield.Application;
using DevShield.Infrastructure;
using DevShield.Infrastructure.GitHub;
using Hangfire;
using Microsoft.EntityFrameworkCore;

namespace DevShield.Api;

internal static class GitHubIntegrationRoutes
{
    private const int MaxBodyBytes = 1024 * 1024;

    public static void AddGitHubIntegration(this IServiceCollection services)
    {
        services.AddMemoryCache();
        services.AddSingleton<GitHubGateway>();
        services.AddSingleton<IGitHubClaimGateway>(provider => provider.GetRequiredService<GitHubGateway>());
        services.AddSingleton<IGitHubGateway>(provider => provider.GetRequiredService<GitHubGateway>());
        services.AddHttpClient(GitHubGateway.ClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
            client.MaxResponseContentBufferSize = 9 * 1024 * 1024;
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
            .RemoveAllLoggers();
        services.AddScoped<IGitHubSessionStore, GitHubSessionStore>();
        services.AddScoped<GitHubChallengeStore>();
        services.AddScoped<InstallationService>();
        services.AddScoped<GitHubWebhookInbox>();
        services.AddScoped<GitHubWebhookProcessor>();
        services.AddScoped<GitHubDeliveryJob>();
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy("github-auth", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
            options.AddPolicy("github-management", context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirst("sub")?.Value ?? "anonymous",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1) }));
            options.AddPolicy("github-webhooks", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 600, Window = TimeSpan.FromMinutes(1) }));
        });
    }

    public static void MapGitHubIntegration(this WebApplication app)
    {
        var api = app.MapGroup("/api/v1");
        GitHubAuthRoutes.Map(api);
        var github = api.MapGroup("/github").RequireRateLimiting("github-management");
        github.MapGet("/install-url", InstallUrl).RequireAuthorization().Produces<InstallationUrlResponse>()
            .ProducesProblem(StatusCodes.Status403Forbidden);
        GitHubClaimRoutes.Map(github);
        github.MapGet("/setup", Setup).AddEndpointFilter(GitHubAuthRoutes.HandleProviderError).RequireRateLimiting("github-auth").Produces(StatusCodes.Status302Found)
            .ProducesProblem(StatusCodes.Status400BadRequest);
        github.MapGet("/installations", ListInstallations).RequireAuthorization().Produces<InstallationSummary[]>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        github.MapGet("/installations/{id:guid}/repositories", ListInstallationRepositories).RequireAuthorization()
            .Produces<GitHubRepositoryInfo[]>().ProducesProblem(StatusCodes.Status404NotFound);

        var repos = api.MapGroup("/repositories").RequireAuthorization().RequireRateLimiting("github-management");
        repos.MapGet("/{id:guid}/webhooks", DeliveryHistory).Produces<DeliveryReport>().ProducesProblem(404);
        repos.MapPost("/{id:guid}/pull-requests/sync", SyncOpenPulls).Produces(204).ProducesProblem(403).ProducesProblem(404);
        repos.MapPost("", Connect).Produces<RepositorySummary>().ProducesProblem(400).ProducesProblem(403).ProducesProblem(409).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesValidationProblem();
        repos.MapGet("", ListRepositories).Produces<Page<RepositorySummary>>().ProducesValidationProblem();
        repos.MapGet("/{id:guid}", GetRepository).Produces<RepositorySummary>().ProducesProblem(StatusCodes.Status404NotFound);
        repos.MapDelete("/{id:guid}", Disconnect).Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);
        repos.MapPost("/{id:guid}/sync", Sync).Produces<RepositorySummary>().ProducesProblem(StatusCodes.Status404NotFound);
        app.MapPost("/api/webhooks/github", Webhook).RequireRateLimiting("github-webhooks")
            .Produces(StatusCodes.Status202Accepted).ProducesProblem(StatusCodes.Status400BadRequest);
    }

    private static async Task<IResult> InstallUrl(Guid workspaceId, HttpContext context, IConfiguration config,
        InstallationService installations, GitHubChallengeStore challenges, IGitHubGateway github,
        CancellationToken cancellationToken)
    {
        GitHubAuthRoutes.ProtectResponse(context);
        if (!GitHubAuthRoutes.IsSameOriginWrite(context, config) ||
            !ApiFoundation.TryGetUserId(context.User, out var user) ||
            !Guid.TryParse(context.User.FindFirst("sid")?.Value, out var session) ||
            !await installations.IsOwnerAsync(user, workspaceId, cancellationToken))
        {
            return Results.Problem(statusCode: 403);
        }

        var (state, verifier) = await challenges.CreateAsync("install", cancellationToken, user, workspaceId, session);
        var url = github.InstallationUrl(state);
        GitHubAuthRoutes.WriteChallenge(context, verifier, TimeSpan.FromMinutes(25));
        return Results.Ok(new InstallationUrlResponse(url));
    }

    private static async Task<IResult> Setup(long? installation_id, string? state, HttpContext context,
        GitHubChallengeStore challenges, IGitHubGateway github, IGitHubSessionStore sessions,
        CancellationToken cancellationToken)
    {
        GitHubAuthRoutes.ProtectResponse(context);
        if (installation_id is not > 0)
        {
            return GitHubAuthRoutes.CallbackError(context, "GitHub installation was not completed.", 400);
        }

        var challenge = await challenges.ConsumeAsync(state, GitHubAuthRoutes.BrowserChallenge(context),
            "install", cancellationToken);
        if (challenge?.UserId is not Guid user || challenge.SessionId is not Guid session ||
            challenge.WorkspaceId is not Guid workspace ||
            !await sessions.IsActiveAsync(user, session, cancellationToken))
        {
            return GitHubAuthRoutes.CallbackError(context, "GitHub installation state could not be validated.", 400);
        }

        var (oauthState, verifier) = await challenges.CreateAsync("bind", cancellationToken, user, workspace, session,
            installation_id);
        var url = github.AuthorizationUrl(oauthState, verifier);
        GitHubAuthRoutes.WriteChallenge(context, verifier, TimeSpan.FromMinutes(10));
        return Results.Redirect(url);
    }

    private static async Task<IResult> ListInstallations(Guid workspaceId, HttpContext context,
        InstallationService installations, CancellationToken cancellationToken)
    {
        if (!await IsOwnerAsync(context, workspaceId, installations, cancellationToken))
        {
            return Results.Problem(statusCode: 404);
        }

        return Results.Ok(await installations.ListAsync(workspaceId, cancellationToken));
    }

    private static async Task<IResult> ListInstallationRepositories(Guid id, Guid workspaceId, HttpContext context,
        InstallationService installations, CancellationToken cancellationToken)
    {
        if (!await IsOwnerAsync(context, workspaceId, installations, cancellationToken))
        {
            return Results.Problem(statusCode: 404);
        }

        var rows = await installations.ListRepositoriesAsync(workspaceId, id, cancellationToken);
        return rows is null ? Results.Problem(statusCode: 404) : Results.Ok(rows);
    }

    private static async Task<IResult> Connect(ConnectRepositoryRequest request, HttpContext context,
        IConfiguration config, InstallationService installations, CancellationToken cancellationToken)
    {
        if (!GitHubAuthRoutes.IsSameOriginWrite(context, config))
        {
            return Results.Problem(statusCode: 403);
        }

        if (request.WorkspaceId == Guid.Empty || request.InstallationId == Guid.Empty || request.GitHubRepositoryId <= 0)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["repository"] = ["Valid workspace, installation and GitHub repository IDs are required."]
            });
        }

        if (!ApiFoundation.TryGetUserId(context.User, out var user) ||
            !await installations.IsOwnerAsync(user, request.WorkspaceId, cancellationToken))
        {
            return Results.Problem("Only a workspace owner can connect a repository.", statusCode: 403);
        }

        try
        {
            var repository = await installations.ConnectAsync(user, request, cancellationToken);
            return repository is null ? Results.Problem("Installation unavailable in this workspace.", statusCode: 404) : Results.Ok(repository);
        }
        catch (RepositoryConnectionException error)
        {
            return Results.Problem(error.Message, statusCode: error.Status);
        }
    }

    private static async Task<IResult> ListRepositories(Guid workspaceId, Guid? cursor, int? pageSize, HttpContext context,
        IRepositoryCatalogService catalog, CancellationToken cancellationToken)
    {
        if (!ApiFoundation.TryGetUserId(context.User, out var user))
        {
            return Results.Unauthorized();
        }

        var size = pageSize ?? 25;
        if (size is < 1 or > RepositoryCatalogService.MaxPageSize)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["pageSize"] = ["Use 1 through 100."] });
        }

        return Results.Ok(await catalog.ListAsync(user, workspaceId, cursor, size, cancellationToken));
    }

    internal sealed record DeliveryRow(string EventType, DateTimeOffset CreatedAtUtc, DateTimeOffset? ProcessedAtUtc,
        int Attempts, DateTimeOffset? NextAttemptAtUtc, string? FailureCode);
    internal sealed record DeliveryReport(DateTimeOffset? LastSuccess, DeliveryRow[] Recent);

    private static async Task<IResult> DeliveryHistory(Guid id, Guid workspaceId, HttpContext context,
        IRepositoryCatalogService catalog, ApplicationDbContext database, CancellationToken cancellationToken)
    {
        if (!ApiFoundation.TryGetUserId(context.User, out var user)) return Results.Unauthorized();
        if (await catalog.FindAsync(user, workspaceId, id, cancellationToken) is null)
            return Results.Problem(statusCode: 404);

        var deliveries = database.WebhookDeliveries.AsNoTracking().Where(item =>
            item.WorkspaceId == workspaceId && item.RepositoryId == id &&
            (item.EventType == "workflow_run" || item.EventType == "push" || item.EventType == "pull_request"));
        var last = await deliveries.Where(item => item.FailureCode == null)
            .MaxAsync(item => item.ProcessedAtUtc, cancellationToken);
        var recent = await deliveries.OrderByDescending(item => item.CreatedAtUtc).Take(10)
            .Select(item => new DeliveryRow(item.EventType, item.CreatedAtUtc, item.ProcessedAtUtc,
                item.Attempts, item.NextAttemptAtUtc, item.FailureCode)).ToArrayAsync(cancellationToken);
        return Results.Ok(new DeliveryReport(last, recent));
    }

    private static async Task<IResult> GetRepository(Guid id, Guid workspaceId, HttpContext context,
        IRepositoryCatalogService catalog, CancellationToken cancellationToken)
    {
        if (!ApiFoundation.TryGetUserId(context.User, out var user))
        {
            return Results.Unauthorized();
        }

        var result = await catalog.FindAsync(user, workspaceId, id, cancellationToken);
        return result is null ? Results.Problem(statusCode: 404) : Results.Ok(result);
    }

    private static async Task<IResult> SyncOpenPulls(Guid id, Guid workspaceId, HttpContext context,
        IConfiguration config, GitHubWebhookProcessor processor, CancellationToken token)
    {
        if (!GitHubAuthRoutes.IsSameOriginWrite(context, config)) return Results.Problem(statusCode: 403);
        return ApiFoundation.TryGetUserId(context.User, out var user) &&
            await processor.SyncOpenAsync(user, workspaceId, id, token)
            ? Results.NoContent() : Results.Problem(statusCode: 404);
    }

    private static Task<IResult> Disconnect(Guid id, Guid workspaceId, HttpContext context, IConfiguration config,
        InstallationService installations, CancellationToken cancellationToken) =>
        ChangeRepository(id, workspaceId, context, config, installations, true, cancellationToken);

    private static Task<IResult> Sync(Guid id, Guid workspaceId, HttpContext context, IConfiguration config,
        InstallationService installations, CancellationToken cancellationToken) =>
        ChangeRepository(id, workspaceId, context, config, installations, false, cancellationToken);

    private static async Task<IResult> ChangeRepository(Guid id, Guid workspaceId, HttpContext context,
        IConfiguration config, InstallationService installations, bool disconnect, CancellationToken cancellationToken)
    {
        if (!GitHubAuthRoutes.IsSameOriginWrite(context, config))
        {
            return Results.Problem(statusCode: 403);
        }

        if (!ApiFoundation.TryGetUserId(context.User, out var user) ||
            !await installations.IsOwnerAsync(user, workspaceId, cancellationToken))
        {
            return Results.Problem(statusCode: 404);
        }

        var repository = await installations.ChangeAsync(user, workspaceId, id, disconnect, cancellationToken);
        return repository is null ? Results.Problem(statusCode: 404) : disconnect ? Results.NoContent() : Results.Ok(repository);
    }

    private static async Task<IResult> Webhook(HttpRequest request, IConfiguration config, GitHubWebhookInbox inbox,
        CancellationToken cancellationToken)
    {
        var secret = config["GitHub:WebhookSecret"];
        if (string.IsNullOrWhiteSpace(secret))
        {
            return Results.Problem(statusCode: 503);
        }

        var eventType = request.Headers["X-GitHub-Event"].ToString();
        if (!Guid.TryParseExact(request.Headers["X-GitHub-Delivery"].ToString(), "D", out var delivery) ||
            delivery == Guid.Empty || eventType.Length is < 1 or > 100)
        {
            return Results.BadRequest();
        }

        if (request.ContentLength > MaxBodyBytes)
        {
            return Results.StatusCode(413);
        }

        using var body = new MemoryStream();
        var buffer = new byte[8192];
        while (true)
        {
            var count = await request.Body.ReadAsync(buffer.AsMemory(), cancellationToken);
            if (count == 0)
            {
                break;
            }

            if (body.Length + count > MaxBodyBytes)
            {
                return Results.StatusCode(413);
            }

            body.Write(buffer, 0, count);
        }

        var bytes = body.ToArray();
        if (!GitHubWebhook.CheckSignature(bytes, request.Headers["X-Hub-Signature-256"].ToString(), secret))
        {
            return Results.Unauthorized();
        }

        WebhookNotice? notice;
        try
        {
            notice = GitHubWebhook.Read(eventType, bytes);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or
            KeyNotFoundException or FormatException)
        {
            return Results.BadRequest();
        }

        if (notice is not null)
        {
            await inbox.AcceptAsync(delivery, eventType, notice, cancellationToken);
        }

        return Results.Accepted();
    }

    private static Task<bool> IsOwnerAsync(HttpContext context, Guid workspace, InstallationService installations,
        CancellationToken cancellationToken) => ApiFoundation.TryGetUserId(context.User, out var user)
            ? installations.IsOwnerAsync(user, workspace, cancellationToken) : Task.FromResult(false);
}

internal sealed record InstallationUrlResponse(string Url);

public sealed class GitHubDeliveryJob(IServiceScopeFactory scopes, TimeProvider time, ILogger<GitHubDeliveryJob> logger)
{
    public const string JobId = "github-delivery-inbox";

    [DisableConcurrentExecution(60)]
    [AutomaticRetry(Attempts = 0)]
    public async Task DrainAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var now = time.GetUtcNow();
        var ids = await database.WebhookDeliveries.AsNoTracking().Where(item => item.ProcessedAtUtc == null &&
            item.EventMetadataJson != null && item.Attempts < GitHubWebhookProcessor.MaxAttempts &&
            (item.NextAttemptAtUtc == null || item.NextAttemptAtUtc <= now))
            .OrderBy(item => item.CreatedAtUtc).Take(50).Select(item => item.Id).ToListAsync(cancellationToken);
        foreach (var id in ids)
        {
            await using var itemScope = scopes.CreateAsyncScope();
            var processor = itemScope.ServiceProvider.GetRequiredService<GitHubWebhookProcessor>();
            try
            {
                await processor.ProcessAsync(id, cancellationToken);
            }
            catch (Exception error) when (!cancellationToken.IsCancellationRequested)
            {
                var attempts = await database.WebhookDeliveries.Where(item => item.Id == id)
                    .Select(item => item.Attempts).SingleAsync(cancellationToken);
                var delay = TimeSpan.FromSeconds(Math.Min(3600, 15 * (1 << Math.Min(attempts, 8))));
                if (error is GitHubUnavailableException { RetryAfter: { } retryAfter } && retryAfter > delay)
                {
                    delay = retryAfter;
                }

                var retryAt = time.GetUtcNow() + delay;
                var reason = error is GitHubAuthorizationException ? "provider-access" :
                    error is GitHubUnavailableException ? "provider-unavailable" : "processing-error";
                await database.WebhookDeliveries.Where(item => item.Id == id && item.ProcessedAtUtc == null &&
                    item.Attempts == attempts).ExecuteUpdateAsync(update => update
                    .SetProperty(item => item.Attempts, attempts + 1).SetProperty(item => item.NextAttemptAtUtc, retryAt)
                    .SetProperty(item => item.FailureCode, reason).SetProperty(item => item.UpdatedAtUtc, time.GetUtcNow()),
                    cancellationToken);
                logger.LogWarning("GitHub delivery {DeliveryId} failed on attempt {Attempt}: {Reason}",
                    id, attempts + 1, reason);
            }
        }
    }
}
