using System.Security.Claims;
using DevShield.Analysis.Scanning;
using DevShield.Application;
using DevShield.Application.Scanning;
using DevShield.Domain;
using DevShield.Infrastructure.GitHub;
using DevShield.Infrastructure.Scanning;
using Hangfire;
using Microsoft.AspNetCore.SignalR;

namespace DevShield.Api;

internal static class RepositoryScanRoutes
{
    public static void AddRepositoryScanning(this IServiceCollection services, IConfiguration config)
    {
        var limits = config.GetSection("Scan").Get<ScanLimits>() ?? new ScanLimits();
        if (limits is not { MaxRepositoryKiB: > 0, MaxFileBytes: > 0 and <= 1_048_576,
            MaxFiles: > 0 and <= 2000, MaxTotalBytes: > 0 and <= 20_971_520, MaxSeconds: >= 5 and <= 300,
            MaxTreeRequests: > 0 and <= 2000, MaxNodes: > 0 and <= 15000, MaxEdges: > 0 and <= 50000 })
        {
            throw new InvalidOperationException("Repository scan limits are outside supported bounds.");
        }

        services.AddSingleton(limits);
        services.AddSingleton(new TypeScriptIndexer(config["Scan:TypeScriptToolPath"]));
        services.AddSingleton<IRepositoryScanSource>(provider => provider.GetRequiredService<GitHubGateway>());
        services.AddScoped<RepositoryScanner>();
        services.AddScoped<ScanQueryService>();
        services.AddScoped<IScanProgressPublisher, ScanProgressPublisher>();
        services.AddSingleton<IUserIdProvider, ScanHubUserId>();
        services.AddScoped<RepositoryScanJob>();
    }

    public static void MapRepositoryScanning(this WebApplication app)
    {
        var routes = app.MapGroup("/api/v1/repositories/{id:guid}")
            .RequireAuthorization().RequireRateLimiting("github-management");
        routes.MapPost("/scan", Queue).Produces<ScanSummary>(StatusCodes.Status202Accepted)
            .Produces<ScanSummary>().ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        routes.MapGet("/scans", List).Produces<Page<ScanSummary>>();
        routes.MapGet("/scans/{scanId:guid}", Get).Produces<ScanSummary>().ProducesProblem(StatusCodes.Status404NotFound);
        routes.MapGet("/files", Files).Produces<ScanInventoryPage<ScanFileSummary>>();
        routes.MapGet("/symbols", Symbols).Produces<ScanInventoryPage<ScanSymbolSummary>>();
        routes.MapGet("/dependencies", Dependencies).Produces<ScanGraph>();
        routes.MapGet("/endpoints", Endpoints).Produces<ScanInventoryPage<ScanEndpointSummary>>();
    }

    private static async Task<IResult> Queue(Guid id, Guid workspaceId, HttpContext context, IConfiguration configuration,
        RepositoryScanner scanner, CancellationToken token)
    {
        if (!GitHubAuthRoutes.IsSameOriginWrite(context, configuration))
        {
            return Results.Problem(statusCode: 403);
        }

        if (!ApiFoundation.TryGetUserId(context.User, out var user))
        {
            return Results.Unauthorized();
        }

        if (!configuration.GetValue<bool>("Hangfire:Enabled"))
        {
            return Results.Problem("Repository scanning requires background processing.", statusCode: 503);
        }

        var scan = await scanner.QueueAsync(user, workspaceId, id, token);
        if (scan is null)
        {
            return Results.Problem(statusCode: 404);
        }

        return scan.Status is ScanStatus.Queued or ScanStatus.Running
            ? Results.Accepted($"/api/v1/repositories/{id}/scans/{scan.Id}?workspaceId={workspaceId}", scan)
            : Results.Ok(scan);
    }

    private static async Task<IResult> List(Guid id, Guid workspaceId, Guid? cursor, int? pageSize,
        ClaimsPrincipal principal, IRepositoryCatalogService catalog, ScanQueryService queries, CancellationToken token)
    {
        if (!await Visible(principal, workspaceId, id, catalog, token))
        {
            return Results.Problem(statusCode: 404);
        }

        var size = pageSize ?? 25;
        return ValidPageSize(size) ? Results.Ok(await queries.ListAsync(workspaceId, id, cursor, size, token)) :
            PageSizeProblem();
    }

    private static async Task<IResult> Get(Guid id, Guid workspaceId, Guid scanId, ClaimsPrincipal principal,
        IRepositoryCatalogService catalog, ScanQueryService queries, CancellationToken token)
    {
        if (!await Visible(principal, workspaceId, id, catalog, token))
        {
            return Results.Problem(statusCode: 404);
        }

        var scan = await queries.FindAsync(workspaceId, id, scanId, token);
        return scan is null ? Results.Problem(statusCode: 404) : Results.Ok(scan);
    }

    private static Task<IResult> Files(Guid id, Guid workspaceId, Guid? scanId, Guid? cursor, int? pageSize,
        ClaimsPrincipal principal, IRepositoryCatalogService catalog, ScanQueryService queries, CancellationToken token) =>
        Inventory(id, workspaceId, scanId, cursor, pageSize, principal, catalog, queries, queries.FilesAsync, token);

    private static Task<IResult> Symbols(Guid id, Guid workspaceId, Guid? scanId, Guid? cursor, int? pageSize,
        ClaimsPrincipal principal, IRepositoryCatalogService catalog, ScanQueryService queries, CancellationToken token) =>
        Inventory(id, workspaceId, scanId, cursor, pageSize, principal, catalog, queries, queries.SymbolsAsync, token);

    private static Task<IResult> Endpoints(Guid id, Guid workspaceId, Guid? scanId, Guid? cursor, int? pageSize,
        ClaimsPrincipal principal, IRepositoryCatalogService catalog, ScanQueryService queries, CancellationToken token) =>
        Inventory(id, workspaceId, scanId, cursor, pageSize, principal, catalog, queries, queries.EndpointsAsync, token);

    private static async Task<IResult> Inventory<T>(Guid repository, Guid workspace, Guid? scanId, Guid? cursor,
        int? pageSize, ClaimsPrincipal principal, IRepositoryCatalogService catalog, ScanQueryService queries,
        Func<Guid, Guid, Guid, Guid?, int, CancellationToken, Task<Page<T>>> page, CancellationToken token)
    {
        if (!await Visible(principal, workspace, repository, catalog, token))
        {
            return Results.Problem(statusCode: 404);
        }

        var size = pageSize ?? 25;
        if (!ValidPageSize(size))
        {
            return PageSizeProblem();
        }

        var scan = await queries.ResolveAsync(workspace, repository, scanId, token);
        if (scan is Guid resolved)
        {
            return Results.Ok(new ScanInventoryPage<T>(scan, await page(workspace, repository, resolved, cursor, size, token)));
        }

        return scanId is null
            ? Results.Ok(new ScanInventoryPage<T>(scan, new Page<T>([], null)))
            : Results.Problem(statusCode: 404);
    }

    private static async Task<IResult> Dependencies(Guid id, Guid workspaceId, Guid? scanId, Guid? root,
        int? depth, int? maxNodes, ClaimsPrincipal principal, IRepositoryCatalogService catalog, ScanQueryService queries,
        CancellationToken token)
    {
        if (!await Visible(principal, workspaceId, id, catalog, token))
        {
            return Results.Problem(statusCode: 404);
        }

        var layers = depth ?? 3;
        var size = maxNodes ?? 100;
        if (layers is < 0 or > 8 || size is < 1 or > 500)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["graph"] = ["Use depth 0–8 and maxNodes 1–500."]
            });
        }

        var scan = await queries.ResolveAsync(workspaceId, id, scanId, token);
        if (scan is null)
        {
            return scanId is null && root is null
                ? Results.Ok(new ScanGraph(null, [], [], false)) : Results.Problem(statusCode: 404);
        }

        var graph = await queries.GraphAsync(workspaceId, id, scan.Value, root, layers, size, token);
        return graph is null ? Results.Problem(statusCode: 404) : Results.Ok(graph);
    }

    private static async Task<bool> Visible(ClaimsPrincipal principal, Guid workspace, Guid repository,
        IRepositoryCatalogService catalog, CancellationToken token) =>
        ApiFoundation.TryGetUserId(principal, out var user) &&
        await catalog.FindAsync(user, workspace, repository, token) is not null;

    private static bool ValidPageSize(int size) => size is >= 1 and <= RepositoryCatalogService.MaxPageSize;

    private static IResult PageSizeProblem() => Results.ValidationProblem(new Dictionary<string, string[]>
    {
        ["pageSize"] = ["Use 1 through 100."]
    });
}

internal sealed record ScanInventoryPage<T>(Guid? ScanId, Page<T> Page);

public sealed class RepositoryScanJob(IServiceScopeFactory scopes)
{
    public const string JobId = "repository-scan";

    [DisableConcurrentExecution(60)]
    [AutomaticRetry(Attempts = 0)]
    public async Task DrainAsync(CancellationToken token)
    {
        await using var scope = scopes.CreateAsyncScope();
        var due = await scope.ServiceProvider.GetRequiredService<RepositoryScanner>().GetDueAsync(token);
        foreach (var id in due)
        {
            await using var itemScope = scopes.CreateAsyncScope();
            await itemScope.ServiceProvider.GetRequiredService<RepositoryScanner>().ProcessAsync(id, token);
        }
    }
}

internal sealed class ScanHubUserId : IUserIdProvider
{
    public string? GetUserId(HubConnectionContext connection) =>
        ApiFoundation.TryGetUserId(connection.User, out var user) ? user.ToString() : null;
}

internal sealed class ScanProgressPublisher(IHubContext<AnalysisHub> hub, IRepositoryCatalogService catalog) : IScanProgressPublisher
{
    public async Task PublishAsync(Guid userId, Guid workspaceId, Guid repositoryId, Guid scanId, int progress,
        ScanStatus status, CancellationToken cancellationToken)
    {
        if (await catalog.FindAsync(userId, workspaceId, repositoryId, cancellationToken) is not null)
        {
            await hub.Clients.User(userId.ToString()).SendAsync("RepositoryScanProgress",
                new { workspaceId, repositoryId, scanId, progress, status }, cancellationToken);
        }
    }
}
