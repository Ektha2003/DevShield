using DevShield.Application;
using DevShield.Domain;
using DevShield.Infrastructure.GitHub;
using Microsoft.Extensions.Caching.Memory;

namespace DevShield.Api;

internal static class GitHubClaimRoutes
{
    private sealed record Selection(GitHubIdentity Identity, string Token, IReadOnlyList<ClaimableInstallation> Choices);
    private sealed record ClaimKey(Guid User, Guid Workspace, Guid Session);

    internal static void Map(RouteGroupBuilder github)
    {
        github.MapPost("/claims/start", Start).RequireAuthorization().Produces<InstallationUrlResponse>();
        github.MapGet("/claims", List).RequireAuthorization().Produces<ClaimableInstallation[]>();
        github.MapPost("/claims/{installation:long}", Bind).RequireAuthorization().Produces(204);
    }

    private static async Task<ClaimKey?> Owner(HttpContext context, Guid workspace, InstallationService installs,
        CancellationToken token) =>
        ApiFoundation.TryGetUserId(context.User, out var user) &&
        Guid.TryParse(context.User.FindFirst("sid")?.Value, out var session) &&
        await installs.IsOwnerAsync(user, workspace, token) ? new(user, workspace, session) : null;

    private static async Task<IResult> Start(Guid workspaceId, HttpContext context, IConfiguration config,
        InstallationService installs, GitHubChallengeStore challenges, IGitHubClaimGateway github, CancellationToken token)
    {
        GitHubAuthRoutes.ProtectResponse(context);
        if (!GitHubAuthRoutes.IsSameOriginWrite(context, config) ||
            await Owner(context, workspaceId, installs, token) is not { } key) return Results.Forbid();
        var (state, verifier) = await challenges.CreateAsync("claim", token, key.User, workspaceId, key.Session);
        var url = github.ClaimAuthorizationUrl(state, verifier);
        GitHubAuthRoutes.WriteChallenge(context, verifier, TimeSpan.FromMinutes(10));
        return Results.Ok(new InstallationUrlResponse(url));
    }

    internal static async Task<IResult> DiscoverAsync(GitHubChallenge challenge, string code, string verifier,
        IGitHubGateway github, IGitHubClaimGateway gateway, IGitHubSessionStore sessions, InstallationService installs,
        IMemoryCache cache, CancellationToken token)
    {
        if (challenge.UserId is not Guid user || challenge.WorkspaceId is not Guid workspace ||
            challenge.SessionId is not Guid session || !await sessions.IsActiveAsync(user, session, token) ||
            !await installs.IsOwnerAsync(user, workspace, token)) return Results.LocalRedirect("/auth/error?reason=claim-session");

        string? access;
        try
        {
            access = await gateway.ExchangeClaimAsync(code, verifier, token);
        }
        catch (GitHubExchangeException error) when (error.Failure == GitHubExchangeFailure.Credentials)
        {
            return Results.LocalRedirect("/auth/error?reason=app-client");
        }
        if (string.IsNullOrEmpty(access)) return Results.LocalRedirect("/auth/error?reason=exchange");
        var identity = await github.IdentityAsync(access, token);
        if (!await installs.IsIdentityAsync(user, identity.Id, token)) return Results.LocalRedirect("/auth/error?reason=claim-account");
        var choices = await gateway.AccessibleInstallationsAsync(access, token);
        cache.Set(new ClaimKey(user, workspace, session), new Selection(identity, access, choices), TimeSpan.FromMinutes(5));
        return Results.LocalRedirect($"/app/repositories?workspaceId={workspace}&github=claim");
    }

    private static async Task<IResult> List(Guid workspaceId, HttpContext context, InstallationService installs,
        IMemoryCache cache, CancellationToken token)
    {
        GitHubAuthRoutes.ProtectResponse(context);
        if (await Owner(context, workspaceId, installs, token) is not { } key) return Results.Forbid();
        return cache.TryGetValue<Selection>(key, out var selection) && selection is not null
            ? Results.Ok(selection.Choices) : Expired();
    }

    private static async Task<IResult> Bind(Guid workspaceId, long installation, HttpContext context,
        IConfiguration config, InstallationService installs, IMemoryCache cache, CancellationToken token)
    {
        GitHubAuthRoutes.ProtectResponse(context);
        if (!GitHubAuthRoutes.IsSameOriginWrite(context, config) ||
            await Owner(context, workspaceId, installs, token) is not { } key) return Results.Forbid();
        if (!cache.TryGetValue<Selection>(key, out var selection) || selection is null) return Expired();
        if (!selection.Choices.Any(item => item.Id == installation) ||
            !await installs.BindInstallationAsync(key.User, workspaceId, installation, selection.Identity, selection.Token, token))
            return Results.Problem("Workspace ownership and installation administration are required.", statusCode: 403);
        cache.Remove(key);
        return Results.NoContent();
    }

    private static IResult Expired() => Results.Problem("Start linking the installation again.", statusCode: 410);
}
