using System.Security.Claims;
using DevShield.Application;
using DevShield.Application.CodeRipple;
using DevShield.Infrastructure.CodeRipple;
using DevShield.Infrastructure.GitHub;
using Hangfire;

namespace DevShield.Api;
//test
internal static class CodeRippleRoutes
{
    public static void AddCodeRipple(this IServiceCollection services)
    {
        services.AddSingleton<ICodeRippleSource>(provider => provider.GetRequiredService<GitHubGateway>());
        services.AddScoped<ConsumerMappingService>();
        services.AddScoped<RippleSnapshotReader>();
        services.AddScoped<RippleEngine>();
        services.AddScoped<RippleQueue>();
        services.AddScoped<RippleQueries>();
        services.AddScoped<RippleProcessor>();
        services.AddScoped<CodeRippleJob>();
    }

    public static void MapCodeRipple(this WebApplication app)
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
        api.MapPost("/pull-requests/{id:guid}/analyse-impact", Queue).Produces<RippleRunView>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        api.MapGet("/analyses/{id:guid}/impact", Impact).Produces<RippleSummary>();
        api.MapGet("/analyses/{id:guid}/dependency-graph", Graph).Produces<RippleGraphView>();
        api.MapGet("/analyses/{id:guid}/api-changes", ApiChanges).Produces<RippleChanges<ApiChange>>();
        api.MapGet("/analyses/{id:guid}/schema-changes", SchemaChanges).Produces<RippleChanges<SchemaChange>>();
        api.MapPost("/repositories/{id:guid}/consumer-mappings", Map).Produces<ConsumerMappingView>();
        api.MapGet("/repositories/{id:guid}/consumer-mappings", List).Produces<ConsumerMappingView[]>();
        api.MapDelete("/consumer-mappings/{id:guid}", Remove).Produces(StatusCodes.Status204NoContent);
    }

    private static async Task<IResult> Queue(Guid id, Guid workspaceId, RippleRequest? body, ClaimsPrincipal user,
        RippleQueue queue, IConfiguration configuration, CancellationToken token)
    {
        if (!configuration.GetValue<bool>("Hangfire:Enabled"))
        {
            return Results.Problem("CodeRipple requires background processing.", statusCode: 503);
        }

        var run = await queue.QueueAsync(Subject(user), workspaceId, id, body ?? new RippleRequest(), token);
        return run is null ? Results.NotFound() :
            Results.Accepted($"/api/v1/analyses/{run.Id}/impact?workspaceId={workspaceId}", run);
    }

    private static async Task<IResult> Impact(Guid id, Guid workspaceId, ClaimsPrincipal user, RippleQueries queries,
        CancellationToken token) => Found(await queries.SummaryAsync(Subject(user), workspaceId, id, token));

    private static async Task<IResult> Graph(Guid id, Guid workspaceId, ClaimsPrincipal user, RippleQueries queries,
        CancellationToken token) => Found(await queries.GraphAsync(Subject(user), workspaceId, id, token));

    private static async Task<IResult> ApiChanges(Guid id, Guid workspaceId, ClaimsPrincipal user, RippleQueries queries,
        CancellationToken token) => Found(await queries.ApiAsync(Subject(user), workspaceId, id, token));

    private static async Task<IResult> SchemaChanges(Guid id, Guid workspaceId, ClaimsPrincipal user, RippleQueries queries,
        CancellationToken token) => Found(await queries.SchemaAsync(Subject(user), workspaceId, id, token));

    private static async Task<IResult> Map(Guid id, Guid workspaceId, WriteConsumerMapping body, ClaimsPrincipal user,
        ConsumerMappingService mappings, CancellationToken token) =>
        Found(await mappings.CreateAsync(Subject(user), workspaceId, id, body, token));

    private static async Task<IResult> List(Guid id, Guid workspaceId, ClaimsPrincipal user, ConsumerMappingService mappings,
        CancellationToken token) => Found(await mappings.ListAsync(Subject(user), workspaceId, id, token));

    private static async Task<IResult> Remove(Guid id, Guid workspaceId, ClaimsPrincipal user, ConsumerMappingService mappings,
        CancellationToken token) => await mappings.RemoveAsync(Subject(user), workspaceId, id, token)
        ? Results.NoContent() : Results.NotFound();

    private static Guid Subject(ClaimsPrincipal principal) => ApiFoundation.TryGetUserId(principal, out var id)
        ? id : throw new GitHubAuthorizationException();

    private static IResult Found<T>(T? value) where T : class => value is null ? Results.NotFound() : Results.Ok(value);
}

public sealed class CodeRippleJob(IServiceScopeFactory scopes)
{
    public const string JobId = "code-ripple";

    [DisableConcurrentExecution(60)]
    [AutomaticRetry(Attempts = 0)]
    public async Task DrainAsync(CancellationToken token)
    {
        await using var scope = scopes.CreateAsyncScope();
        var ids = await scope.ServiceProvider.GetRequiredService<RippleProcessor>().DueAsync(token);
        foreach (var id in ids)
        {
            await using var item = scopes.CreateAsyncScope();
            await item.ServiceProvider.GetRequiredService<RippleProcessor>().ProcessAsync(id, token);
        }
    }
}
