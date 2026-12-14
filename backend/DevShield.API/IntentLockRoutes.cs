using System.Security.Claims;
using DevShield.Analysis.IntentLock;
using DevShield.Application;
using DevShield.Application.IntentLock;
using DevShield.Domain;
using DevShield.Infrastructure.GitHub;
using DevShield.Infrastructure.IntentLock;
using Hangfire;

namespace DevShield.Api;

internal static class IntentLockRoutes
{
    public static void AddIntentLock(this IServiceCollection services)
    {
        services.AddSingleton<IntentEvaluator>();
        services.AddSingleton<IIntentGitHubSource>(provider => provider.GetRequiredService<GitHubGateway>());
        services.AddSingleton<IIntentDiscovery>(provider => provider.GetRequiredService<GitHubGateway>());
        services.AddScoped<IntentDiscoveryService>();
        services.AddScoped<IIntentApproval>(provider => provider.GetRequiredService<IntentDiscoveryService>());
        services.AddScoped<IntentPolicyService>();
        services.AddScoped<IntentRunQueue>();
        services.AddScoped<IntentRunProcessor>();
        services.AddScoped<IntentLockJob>();
    }

    public static void MapIntentLock(this WebApplication app)
    {
        var api = app.MapGroup("/api/v1").RequireAuthorization().RequireRateLimiting("github-management");
        api.AddEndpointFilter(async (invocation, next) =>
        {
            var context = invocation.HttpContext;
            if (!HttpMethods.IsGet(context.Request.Method) &&
                !GitHubAuthRoutes.IsSameOriginWrite(context, app.Configuration))
            {
                return Results.Problem(statusCode: 403);
            }

            return await next(invocation);
        });

        var discovery = api.MapGroup("/repositories/{id:guid}/intent-discovery");
        discovery.MapGet("/options", async (Guid id, Guid workspaceId, ClaimsPrincipal user,
            IntentDiscoveryService service, CancellationToken token) =>
            Found(await service.ReadAsync(Subject(user), workspaceId, id,
                (source, repo, ct) => source.OptionsAsync(repo, ct), token))).Produces<IntentOptions>();
        discovery.MapGet("/tree", async (Guid id, Guid workspaceId, string branch, ClaimsPrincipal user,
            IntentDiscoveryService service, CancellationToken token) =>
            Found(await service.ReadAsync(Subject(user), workspaceId, id,
                (source, repo, ct) => source.TreeAsync(repo, branch, ct), token))).Produces<IntentTree>();
        discovery.MapGet("/changes", async (Guid id, Guid workspaceId, int number, ClaimsPrincipal user,
            IntentDiscoveryService service, CancellationToken token) =>
            Found(await service.ReadAsync(Subject(user), workspaceId, id,
                (_, repo, ct) => service.ChangesAsync(repo, number, ct), token))).Produces<IntentChanges>();
        discovery.MapGet("/workflow", async (Guid id, Guid workspaceId, string branch, long workflowId, ClaimsPrincipal user,
            IntentDiscoveryService service, CancellationToken token) =>
            Found(await service.ReadAsync(Subject(user), workspaceId, id,
                (source, repo, ct) => source.WorkflowAsync(repo, branch, workflowId, ct), token))).Produces<WorkflowBaseline>();
        api.MapPost("/intents/{id:guid}/archive", async (Guid id, Guid workspaceId, ClaimsPrincipal user,
            IntentPolicyService policy, CancellationToken token) =>
            Found(await policy.ChangeStatusAsync(Subject(user), workspaceId, id, IntentStatus.Archived, token))).Produces<IntentView>();
        api.MapGet("/repositories/{id:guid}/intents", ListIntents).Produces<IntentView[]>();
        api.MapGet("/repositories/{id:guid}/pull-requests", ListPulls).Produces<IntentPullView[]>();
        api.MapPost("/repositories/{id:guid}/intents", CreateIntent).Produces<IntentView>();
        api.MapGet("/intents/{id:guid}", GetIntent).Produces<IntentView>().ProducesProblem(StatusCodes.Status404NotFound);
        api.MapPut("/intents/{id:guid}", UpdateIntent).Produces<IntentView>();
        api.MapDelete("/intents/{id:guid}", Cancel).Produces(StatusCodes.Status204NoContent);
        api.MapPost("/intents/{id:guid}/activate", Activate).Produces<IntentView>();
        api.MapPost("/intents/{id:guid}/complete", Complete).Produces<IntentView>();
        api.MapPost("/intents/{id:guid}/link-pull-request", Link).Produces<IntentView>();
        api.MapGet("/repositories/{id:guid}/protection-rules", ListRules).Produces<RuleView[]>();
        api.MapPost("/repositories/{id:guid}/protection-rules", CreateRule).Produces<RuleView>();
        api.MapPut("/protection-rules/{id:guid}", UpdateRule).Produces<RuleView>();
        api.MapDelete("/protection-rules/{id:guid}", DeleteRule).Produces(StatusCodes.Status204NoContent);
        api.MapGet("/pull-requests/{id:guid}/intent-overrides", ListOverrides).Produces<OverrideView[]>();
        api.MapPost("/pull-requests/{id:guid}/intent-overrides", CreateOverride).Produces<OverrideView>();
        api.MapDelete("/pull-requests/{id:guid}/intent-overrides/{overrideId:guid}", RevokeOverride).Produces(StatusCodes.Status204NoContent);
        api.MapGet("/intent-runs/{id:guid}", GetRun).Produces<IntentRunView>();
        api.MapGet("/intent-runs/{id:guid}/findings", Findings).Produces<Page<IntentFindingView>>();
        api.MapPost("/pull-requests/{id:guid}/analyse-intent", Analyse).Produces<IntentRunView>(StatusCodes.Status202Accepted);
    }

    private static async Task<IResult> ListIntents(Guid id, Guid workspaceId, Guid? cursor, int? pageSize, ClaimsPrincipal user,
        IntentPolicyService policy, CancellationToken token) =>
        Found(await policy.ListIntentsAsync(Subject(user), workspaceId, id, cursor, PageSize(pageSize), token));

    private static async Task<IResult> CreateIntent(Guid id, Guid workspaceId, WriteIntent body, ClaimsPrincipal user,
        IntentPolicyService policy, CancellationToken token) =>
        Found(await policy.WriteIntentAsync(Subject(user), workspaceId, id, null, body, token));

    private static async Task<IResult> GetIntent(Guid id, Guid workspaceId, ClaimsPrincipal user,
        IntentPolicyService policy, CancellationToken token) =>
        Found(await policy.GetIntentAsync(Subject(user), workspaceId, id, token));

    private static async Task<IResult> ListPulls(Guid id, Guid workspaceId, int? before, int? pageSize,
        ClaimsPrincipal user, IntentPolicyService policy, CancellationToken token) =>
        Found(await policy.ListPullsAsync(Subject(user), workspaceId, id, before, PageSize(pageSize), token));

    private static async Task<IResult> UpdateIntent(Guid id, Guid workspaceId, WriteIntent body, ClaimsPrincipal user,
        IntentPolicyService policy, CancellationToken token) =>
        Found(await policy.WriteIntentAsync(Subject(user), workspaceId, Guid.Empty, id, body, token));

    private static async Task<IResult> Cancel(Guid id, Guid workspaceId, ClaimsPrincipal user,
        IntentPolicyService policy, CancellationToken token) =>
        Deleted(await policy.ChangeStatusAsync(Subject(user), workspaceId, id, IntentStatus.Cancelled, token));

    private static async Task<IResult> Activate(Guid id, Guid workspaceId, ClaimsPrincipal user,
        IntentPolicyService policy, CancellationToken token) =>
        Found(await policy.ChangeStatusAsync(Subject(user), workspaceId, id, IntentStatus.Active, token));

    private static async Task<IResult> Complete(Guid id, Guid workspaceId, ClaimsPrincipal user,
        IntentPolicyService policy, CancellationToken token) =>
        Found(await policy.ChangeStatusAsync(Subject(user), workspaceId, id, IntentStatus.Completed, token));

    private static async Task<IResult> Link(Guid id, Guid workspaceId, LinkPullRequest body, ClaimsPrincipal user,
        IntentPolicyService policy, CancellationToken token) =>
        Found(await policy.LinkAsync(Subject(user), workspaceId, id, body.PullRequestId, token));

    private static async Task<IResult> ListRules(Guid id, Guid workspaceId, ClaimsPrincipal user,
        IntentPolicyService policy, CancellationToken token) =>
        Found(await policy.ListRulesAsync(Subject(user), workspaceId, id, token));

    private static async Task<IResult> CreateRule(Guid id, Guid workspaceId, WriteRule body, ClaimsPrincipal user,
        IntentPolicyService policy, CancellationToken token) =>
        Found(await policy.WriteRuleAsync(Subject(user), workspaceId, id, null, body, token));

    private static async Task<IResult> UpdateRule(Guid id, Guid workspaceId, WriteRule body, ClaimsPrincipal user,
        IntentPolicyService policy, CancellationToken token) =>
        Found(await policy.WriteRuleAsync(Subject(user), workspaceId, Guid.Empty, id, body, token));

    private static async Task<IResult> DeleteRule(Guid id, Guid workspaceId, ClaimsPrincipal user,
        IntentPolicyService policy, CancellationToken token) =>
        Deleted(await policy.WriteRuleAsync(Subject(user), workspaceId, Guid.Empty, id, null, token));

    private static async Task<IResult> ListOverrides(Guid id, Guid workspaceId, ClaimsPrincipal user,
        IntentPolicyService policy, CancellationToken token) =>
        Found(await policy.ListOverridesAsync(Subject(user), workspaceId, id, token));

    private static async Task<IResult> CreateOverride(Guid id, Guid workspaceId, WriteOverride body, ClaimsPrincipal user,
        IntentPolicyService policy, CancellationToken token) =>
        Found(await policy.WriteOverrideAsync(Subject(user), workspaceId, id, null, body, token));

    private static async Task<IResult> RevokeOverride(Guid id, Guid workspaceId, Guid overrideId, ClaimsPrincipal user,
        IntentPolicyService policy, CancellationToken token) =>
        Deleted(await policy.WriteOverrideAsync(Subject(user), workspaceId, id, overrideId, null, token));

    private static async Task<IResult> GetRun(Guid id, Guid workspaceId, ClaimsPrincipal user,
        IntentRunQueue queue, CancellationToken token) =>
        Found(await queue.GetAsync(Subject(user), workspaceId, id, token));

    private static async Task<IResult> Findings(Guid id, Guid workspaceId, Guid? cursor, int? pageSize, ClaimsPrincipal user,
        IntentRunQueue queue, CancellationToken token) =>
        Found(await queue.FindingsAsync(Subject(user), workspaceId, id, cursor, PageSize(pageSize), token));

    private static async Task<IResult> Analyse(Guid id, Guid workspaceId, ClaimsPrincipal user,
        IntentRunQueue queue, CancellationToken token)
    {
        var run = await queue.EnqueueAsync(Subject(user), workspaceId, id, token);
        return run is null ? Results.NotFound() :
            Results.Accepted($"/api/v1/intent-runs/{run.Id}?workspaceId={workspaceId}", run);
    }

    private static Guid Subject(ClaimsPrincipal principal) => ApiFoundation.TryGetUserId(principal, out var id)
        ? id : throw new GitHubAuthorizationException();

    private static int PageSize(int? size) => size switch
    {
        null => 25,
        >= 1 and <= 100 => size.Value,
        _ => throw new IntentValidationException("Use a page size between 1 and 100.")
    };

    private static IResult Found<T>(T? value) where T : class =>
        value is null ? Results.NotFound() : Results.Ok(value);

    private static IResult Deleted<T>(T? value) where T : class =>
        value is null ? Results.NotFound() : Results.NoContent();

    internal sealed record LinkPullRequest(Guid PullRequestId);
}

public sealed class IntentLockJob(IServiceScopeFactory scopes)
{
    public const string JobId = "intent-lock";

    [DisableConcurrentExecution(60)]
    [AutomaticRetry(Attempts = 0)]
    public async Task DrainAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var ids = await scope.ServiceProvider.GetRequiredService<IntentRunProcessor>().DueAsync(cancellationToken);
        foreach (var id in ids)
        {
            await using var item = scopes.CreateAsyncScope();
            await item.ServiceProvider.GetRequiredService<IntentRunProcessor>().ProcessAsync(id, cancellationToken);
        }
    }
}
