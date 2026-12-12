using System.Security.Claims;
using DevShield.Application;
using DevShield.Application.IntentLock;
using DevShield.Application.Pipeline;
using DevShield.Infrastructure;
using DevShield.Infrastructure.GitHub;
using DevShield.Infrastructure.Pipeline;
using Hangfire;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace DevShield.Api;

internal static class PipelineRoutes
{
    internal static void AddPipeline(this IServiceCollection services, IConfiguration configuration)
    {
        if (configuration["PublicAppUrl"] is { Length: > 0 } configured &&
            (!Uri.TryCreate(configured, UriKind.Absolute, out var origin) || origin.Scheme != Uri.UriSchemeHttps ||
             origin.PathAndQuery != "/" || origin.UserInfo.Length != 0 || origin.Fragment.Length != 0))
            throw new InvalidOperationException("PublicAppUrl must be an HTTPS origin.");
        var risk = configuration.GetSection("Risk").Get<RiskPolicy>() ?? new RiskPolicy();
        if (!Enum.IsDefined(risk.ConfirmedFloor) || !Enum.IsDefined(risk.PotentialCeiling) ||
            !Enum.IsDefined(risk.IncompleteFloor))
        {
            throw new InvalidOperationException("Risk settings must be valid risk levels.");
        }
        services.AddSingleton(risk);
        services.AddSingleton<IPipelineCheckGateway>(provider => provider.GetRequiredService<GitHubGateway>());
        services.AddScoped<PipelineCheckPublisher>();
        services.AddScoped<PipelineProcessor>();
        services.AddScoped<PipelineQueue>();
        services.AddScoped<PipelineQueries>();
        services.AddScoped<IPipelineProgress, PipelineProgressPublisher>();
        services.AddScoped<PipelineJob>();
    }

    internal static void MapPipeline(this WebApplication app)
    {
        var api = app.MapGroup("/api/v1").RequireAuthorization().RequireRateLimiting("github-management");
        api.AddEndpointFilter(async (invocation, next) =>
        {
            var context = invocation.HttpContext;
            if (!HttpMethods.IsGet(context.Request.Method) && !GitHubAuthRoutes.IsSameOriginWrite(context, app.Configuration))
            {
                return Results.Problem(statusCode: 403);
            }

            return await next(invocation);
        });
        api.MapGet("/pull-requests/{id:guid}", Pull).Produces<PullDetails>().ProducesProblem(StatusCodes.Status404NotFound);
        api.MapPost("/pull-requests/{id:guid}/analyse", Analyse).Produces<PipelineReport>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        api.MapGet("/analyses", List).Produces<Page<PipelineReport>>();
        api.MapGet("/analyses/{id:guid}", Report).Produces<PipelineReport>().ProducesProblem(StatusCodes.Status404NotFound);
        api.MapGet("/analyses/{id:guid}/findings", Findings).Produces<Page<PipelineFinding>>();
        api.MapGet("/analyses/{id:guid}/regression-results", Regression).Produces<RegressionReport>();
        api.MapPost("/analyses/{id:guid}/retry", Retry).Produces<PipelineReport>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        api.MapPost("/analyses/{id:guid}/cancel", Cancel).Produces<PipelineReport>().ProducesProblem(StatusCodes.Status404NotFound);
        api.MapGet("/dashboard/summary", Summary).Produces<DashboardSummary>();
        api.MapGet("/dashboard/trends", Trends).Produces<DashboardDay[]>();
    }

    private static async Task<IResult> Pull(Guid id, Guid workspaceId, ClaimsPrincipal user, PipelineQueries queries,
        CancellationToken token) => Found(await queries.PullAsync(Subject(user), workspaceId, id, token));

    private static async Task<IResult> Analyse(Guid id, Guid workspaceId, ClaimsPrincipal user, PipelineQueue queue,
        IConfiguration configuration, CancellationToken token)
    {
        if (!configuration.GetValue<bool>("Hangfire:Enabled"))
        {
            return Results.Problem("Unified analysis requires background processing.", statusCode: 503);
        }

        return Accepted(await queue.RequestAsync(Subject(user), workspaceId, id, token), workspaceId);
    }

    private static async Task<IResult> List(Guid workspaceId, Guid? repositoryId, Guid? cursor, int? pageSize, bool? includeSuperseded,
        ClaimsPrincipal user, PipelineQueries queries, CancellationToken token) =>
        Results.Ok(await queries.ListAsync(Subject(user), workspaceId, repositoryId, cursor, PageLimit(pageSize), token, includeSuperseded == true));

    private static async Task<IResult> Report(Guid id, Guid workspaceId, ClaimsPrincipal user, PipelineQueries queries,
        CancellationToken token) => Found(await queries.GetAsync(Subject(user), workspaceId, id, token));

    private static async Task<IResult> Findings(Guid id, Guid workspaceId, Guid? cursor, int? pageSize, ClaimsPrincipal user,
        PipelineQueries queries, CancellationToken token) =>
        Found(await queries.FindingsAsync(Subject(user), workspaceId, id, cursor, PageLimit(pageSize), token));

    private static async Task<IResult> Regression(Guid id, Guid workspaceId, ClaimsPrincipal user, PipelineQueries queries,
        CancellationToken token) => Found(await queries.RegressionAsync(Subject(user), workspaceId, id, token));

    private static async Task<IResult> Retry(Guid id, Guid workspaceId, ClaimsPrincipal user, PipelineQueue queue,
        PipelineQueries queries, IConfiguration configuration, CancellationToken token)
    {
        if (!configuration.GetValue<bool>("Hangfire:Enabled"))
        {
            return Results.Problem("Unified analysis requires background processing.", statusCode: 503);
        }

        var actor = Subject(user);
        var previous = await queries.GetAsync(actor, workspaceId, id, token);
        return previous is null ? Results.NotFound() :
            Accepted(await queue.RequestAsync(actor, workspaceId, previous.PullRequestId, token, id), workspaceId);
    }

    private static async Task<IResult> Cancel(Guid id, Guid workspaceId, ClaimsPrincipal user, PipelineQueue queue,
        IPipelineProgress progress, ILogger<PipelineJob> logger, CancellationToken token)
    {
        var run = await queue.CancelAsync(Subject(user), workspaceId, id, token);
        if (run is not null)
        {
            try
            {
                await progress.PublishAsync(new ReportProgress(workspaceId, run.RepositoryId, id, run.HeadSha,
                    run.Status, run.Progress), token);
            }
            catch (Exception exception) when (!token.IsCancellationRequested)
            {
                logger.LogWarning("Progress broadcast for analysis {AnalysisId} failed with {ErrorType}", id, exception.GetType().Name);
            }
        }

        return Found(run);
    }

    private static async Task<IResult> Summary(Guid workspaceId, ClaimsPrincipal user, PipelineQueries queries,
        CancellationToken token) => Found(await queries.SummaryAsync(Subject(user), workspaceId, token));

    private static async Task<IResult> Trends(Guid workspaceId, int? days, ClaimsPrincipal user, PipelineQueries queries,
        CancellationToken token) => Found(await queries.TrendsAsync(Subject(user), workspaceId, days is null or >= 1 and <= 90
            ? days ?? 30 : throw new IntentValidationException("Trend days must be between 1 and 90."), token));

    private static int PageLimit(int? size) => size is null or >= 1 and <= 100 ? size ?? 50 :
        throw new IntentValidationException("Page size must be between 1 and 100.");

    private static Guid Subject(ClaimsPrincipal principal) => ApiFoundation.TryGetUserId(principal, out var id)
        ? id : throw new GitHubAuthorizationException();

    private static IResult Accepted(PipelineReport? value, Guid workspaceId) => value is null ? Results.NotFound() :
        Results.Accepted($"/api/v1/analyses/{value.Id}?workspaceId={workspaceId}", value);

    private static IResult Found<T>(T? value) where T : class => value is null ? Results.NotFound() : Results.Ok(value);
}

public sealed class PipelineJob(IServiceScopeFactory scopes)
{
    public const string JobId = "unified-pr-analysis";

    [DisableConcurrentExecution(60)]
    [AutomaticRetry(Attempts = 0)]
    public async Task DrainAsync(CancellationToken token)
    {
        await using var scope = scopes.CreateAsyncScope();
        var ids = await scope.ServiceProvider.GetRequiredService<PipelineProcessor>().DueAsync(token);
        foreach (var id in ids)
        {
            await using var item = scopes.CreateAsyncScope();
            await item.ServiceProvider.GetRequiredService<PipelineProcessor>().ProcessAsync(id, token);
        }
    }

    [DisableConcurrentExecution(60)]
    [AutomaticRetry(Attempts = 0)]
    public async Task PublishPendingAsync(CancellationToken token)
    {
        await using var scope = scopes.CreateAsyncScope();
        var ids = await scope.ServiceProvider.GetRequiredService<PipelineCheckPublisher>().DueAsync(token);
        foreach (var id in ids)
        {
            await using var item = scopes.CreateAsyncScope();
            await item.ServiceProvider.GetRequiredService<PipelineCheckPublisher>().PublishAsync(id, token);
        }
    }
}

internal sealed class PipelineProgressPublisher(ApplicationDbContext database, IHubContext<AnalysisHub> hub) : IPipelineProgress
{
    public async Task PublishAsync(ReportProgress progress, CancellationToken token)
    {
        var users = await (from run in database.AnalysisRuns.AsNoTracking()
                           join repository in database.Repositories on run.RepositoryId equals repository.Id
                           join installation in database.GitHubInstallations on repository.GitHubInstallationId equals installation.Id
                           join member in database.WorkspaceMembers on run.WorkspaceId equals member.WorkspaceId
                           where run.Id == progress.AnalysisId && run.RepositoryId == progress.RepositoryId &&
                               run.WorkspaceId == progress.WorkspaceId && run.HeadSha == progress.HeadSha &&
                               run.AnalyzerVersion == PipelineQueue.Version && run.SupersededAtUtc == null &&
                               run.Status == progress.Status && run.PipelineProgress == progress.Progress &&
                               repository.WorkspaceId == run.WorkspaceId && repository.Status == Domain.RepositoryStatus.Connected &&
                               installation.WorkspaceId == run.WorkspaceId && installation.SuspendedAtUtc == null &&
                               (member.Role == Domain.WorkspaceRole.Owner || database.RepositoryGrants.Any(grant =>
                                   grant.WorkspaceId == member.WorkspaceId && grant.RepositoryId == repository.Id &&
                                   grant.UserId == member.UserId))
                           select member.UserId).Distinct().ToListAsync(token);
        if (users.Count > 0)
        {
            await hub.Clients.Users(users.Select(user => user.ToString()).ToArray()).SendAsync("AnalysisProgress", progress, token);
        }
    }
}
