using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using DevShield.Application;
using DevShield.Infrastructure.GitHub;
using Microsoft.IdentityModel.Tokens;

namespace DevShield.Api;

internal static class GitHubAuthRoutes
{
    internal const string AccessCookie = "__Host-devshield-access";
    private const string RefreshCookie = "__Host-devshield-refresh";
    private const string StateCookie = "__Host-devshield-github";
    private static readonly TimeSpan AccessLifetime = TimeSpan.FromMinutes(5);

    public static void Map(RouteGroupBuilder api)
    {
        var auth = api.MapGroup("/auth");
        auth.MapGet("/github", Start).RequireRateLimiting("github-auth")
            .Produces(StatusCodes.Status302Found).ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        auth.MapGet("/github/callback", Callback).AddEndpointFilter(HandleProviderError).RequireRateLimiting("github-auth")
            .Produces(StatusCodes.Status302Found).ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);
        auth.MapPost("/refresh", Refresh).RequireRateLimiting("github-auth")
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);
        auth.MapPost("/logout", Logout).RequireRateLimiting("github-auth")
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status403Forbidden);
        auth.MapGet("/me", Me).RequireAuthorization().Produces<SignedInUser>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);
    }

    private static async Task<IResult> Start(HttpContext context, IConfiguration config,
        GitHubChallengeStore challenges, IGitHubGateway github, CancellationToken cancellationToken)
    {
        ProtectResponse(context);
        if (Origin(config) is null || config["Auth:SigningKey"] is not { Length: >= 32 })
        {
            return Results.Problem("Configure the HTTPS origin and session signing key.", statusCode: 503);
        }

        var (state, verifier) = await challenges.CreateAsync("login", cancellationToken);
        var url = github.AuthorizationUrl(state, verifier);
        WriteChallenge(context, verifier, TimeSpan.FromMinutes(10));
        return Results.Redirect(url);
    }

    private static async Task<IResult> Callback(string? code, string? state, HttpContext context, IConfiguration config,
        GitHubChallengeStore challenges, IGitHubGateway github, IGitHubSessionStore sessions,
        InstallationService installations, IGitHubClaimGateway claimGateway, Microsoft.Extensions.Caching.Memory.IMemoryCache cache, TimeProvider time, CancellationToken cancellationToken)
    {
        ProtectResponse(context);
        if (code is not { Length: > 0 and <= 256 } ||
            !context.Request.Cookies.TryGetValue(StateCookie, out var verifier))
        {
            return CallbackError(context, "GitHub authorization could not be validated.", 400, "request");
        }

        var challenge = await challenges.ConsumeAsync(state, verifier, "login", cancellationToken) ??
            await challenges.ConsumeAsync(state, verifier, "bind", cancellationToken) ??
            await challenges.ConsumeAsync(state, verifier, "claim", cancellationToken);
        if (challenge is null)
        {
            return CallbackError(context, "GitHub authorization could not be validated.", 400, "request");
        }

        context.Response.Cookies.Delete(StateCookie, Cookie(SameSiteMode.Lax));
        if (challenge.Purpose == "claim")
            return await GitHubClaimRoutes.DiscoverAsync(challenge, code, verifier, github, claimGateway, sessions, installations, cache, cancellationToken);
        var token = await github.ExchangeAsync(code, verifier, cancellationToken);
        if (string.IsNullOrEmpty(token))
        {
            return CallbackError(context, "GitHub authorization could not be completed.", 400);
        }

        var identity = await github.IdentityAsync(token, cancellationToken);
        if (challenge.Purpose == "bind")
        {
            if (challenge.UserId is not Guid user || challenge.SessionId is not Guid session ||
                challenge.WorkspaceId is not Guid workspace || challenge.InstallationNumber is not long installation ||
                !await sessions.IsActiveAsync(user, session, cancellationToken) ||
                !await installations.BindInstallationAsync(user, workspace, installation, identity, token, cancellationToken))
            {
                return CallbackError(context, "GitHub installation authority could not be verified.", 403);
            }

            return Results.LocalRedirect($"/app/repositories?workspaceId={workspace}&github=connected");
        }

        if (context.Request.Cookies.TryGetValue(RefreshCookie, out var oldRefresh) && oldRefresh.Length == 43)
        {
            await sessions.RevokeAsync(oldRefresh, cancellationToken);
        }

        var grant = await sessions.SignInAsync(identity, cancellationToken);
        WriteSession(context, grant, config, time);
        return Results.LocalRedirect("/app");
    }

    private static async Task<IResult> Refresh(HttpContext context, IConfiguration config, TimeProvider time,
        IGitHubSessionStore sessions, CancellationToken cancellationToken)
    {
        ProtectResponse(context);
        if (!IsSameOriginWrite(context, config))
        {
            return Results.Problem(statusCode: 403);
        }

        if (!context.Request.Cookies.TryGetValue(RefreshCookie, out var token) || token.Length != 43)
        {
            return Results.Unauthorized();
        }

        var grant = await sessions.RotateAsync(token, cancellationToken);
        if (grant is null)
        {
            DeleteSession(context);
            return Results.Unauthorized();
        }

        WriteSession(context, grant, config, time);
        return Results.NoContent();
    }

    private static async Task<IResult> Logout(HttpContext context, IConfiguration config,
        IGitHubSessionStore sessions, CancellationToken cancellationToken)
    {
        ProtectResponse(context);
        if (!IsSameOriginWrite(context, config))
        {
            return Results.Problem(statusCode: 403);
        }

        if (context.Request.Cookies.TryGetValue(RefreshCookie, out var token) && token.Length == 43)
        {
            await sessions.RevokeAsync(token, cancellationToken);
        }

        DeleteSession(context);
        context.Response.Cookies.Delete(StateCookie, Cookie(SameSiteMode.Lax));
        return Results.NoContent();
    }

    private static async Task<IResult> Me(HttpContext context, IGitHubSessionStore sessions,
        CancellationToken cancellationToken)
    {
        ProtectResponse(context);
        if (!ApiFoundation.TryGetUserId(context.User, out var user))
        {
            return Results.Unauthorized();
        }

        var profile = await sessions.FindUserAsync(user, cancellationToken);
        return profile is null ? Results.Unauthorized() : Results.Ok(profile);
    }

    internal static async ValueTask<object?> HandleProviderError(EndpointFilterInvocationContext invocation, EndpointFilterDelegate next)
    {
        try { return await next(invocation); }
        catch (GitHubExchangeException error)
        {
            var context = invocation.HttpContext;
            return error.Failure switch
            {
                GitHubExchangeFailure.Credentials => CallbackError(context, "GitHub rejected the sign-in client credentials.", 503, "login-client"),
                GitHubExchangeFailure.Callback => CallbackError(context, "GitHub rejected the callback URL.", 503, "callback"),
                GitHubExchangeFailure.Code => CallbackError(context, "GitHub rejected the authorization code.", 400, "request"),
                GitHubExchangeFailure.Email => CallbackError(context, "Verify your primary email on GitHub.", 403, "email"),
                _ => CallbackError(context, "GitHub could not complete authorization.", 400, "exchange")
            };
        }
        catch (Exception error) when (error is GitHubUnavailableException or GitHubAuthorizationException or HttpRequestException ||
            (error is OperationCanceledException && !invocation.HttpContext.RequestAborted.IsCancellationRequested))
        {
            return CallbackError(invocation.HttpContext, "GitHub could not complete the authorization request.",
                error is GitHubAuthorizationException ? 403 : 503, "provider");
        }
    }

    internal static IResult CallbackError(HttpContext context, string detail, int status, string? reason = null)
    {
        return context.Request.GetTypedHeaders().Accept?.Any(item => item.MediaType.Value == "text/html") == true
            ? Results.LocalRedirect(reason is null ? "/auth/error" : $"/auth/error?reason={reason}")
            : Results.Problem(detail, statusCode: status);
    }

    internal static void WriteChallenge(HttpContext context, string verifier, TimeSpan lifetime)
    {
        var cookie = Cookie(SameSiteMode.Lax);
        cookie.MaxAge = lifetime;
        context.Response.Cookies.Append(StateCookie, verifier, cookie);
    }

    internal static string? BrowserChallenge(HttpContext context) => context.Request.Cookies[StateCookie];

    internal static bool IsSameOriginWrite(HttpContext context, IConfiguration configuration) =>
        context.Request.Headers["X-DevShield-CSRF"] == "1" &&
        (IsAllowedOrigin(context.Request.Headers.Origin.ToString(), configuration) ||
            (HttpMethods.IsGet(context.Request.Method) && !context.Request.Headers.ContainsKey("Origin") &&
                context.Request.Headers["Sec-Fetch-Site"] == "same-origin"));

    internal static bool IsAllowedOrigin(string origin, IConfiguration configuration) =>
        (Origin(configuration) is { } allowed && string.Equals(origin, allowed, StringComparison.OrdinalIgnoreCase)) ||
        IsDevelopmentOrigin(origin, configuration["Auth:DevelopmentOrigin"]);

    private static bool IsDevelopmentOrigin(string origin, string? configuredOrigin)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var requestOrigin) ||
            !Uri.TryCreate(configuredOrigin, UriKind.Absolute, out var allowedOrigin) ||
            allowedOrigin.Scheme != Uri.UriSchemeHttp || !allowedOrigin.IsLoopback ||
            allowedOrigin.AbsolutePath != "/" || !string.IsNullOrEmpty(allowedOrigin.Query) ||
            !string.IsNullOrEmpty(allowedOrigin.Fragment))
        {
            return false;
        }

        return string.Equals(requestOrigin.GetLeftPart(UriPartial.Authority),
            allowedOrigin.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase);
    }

    internal static string? Origin(IConfiguration configuration)
    {
        return Uri.TryCreate(configuration["GitHub:PublicOrigin"], UriKind.Absolute, out var origin) &&
            origin.Scheme == Uri.UriSchemeHttps && string.IsNullOrEmpty(origin.UserInfo) &&
            origin.AbsolutePath == "/" && string.IsNullOrEmpty(origin.Query) && string.IsNullOrEmpty(origin.Fragment)
            ? origin.GetLeftPart(UriPartial.Authority) : null;
    }

    internal static void ProtectResponse(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
    }

    private static void WriteSession(HttpContext context, SessionGrant grant, IConfiguration configuration, TimeProvider time)
    {
        var now = time.GetUtcNow();
        var secret = configuration["Auth:SigningKey"];
        if (secret is null || Encoding.UTF8.GetByteCount(secret) < 32)
        {
            throw new GitHubUnavailableException("Session signing settings are incomplete.");
        }

        var expiresAt = now + AccessLifetime < grant.ExpiresAt ? now + AccessLifetime : grant.ExpiresAt;
        var jwt = new JwtSecurityToken(
            issuer: configuration["Auth:Issuer"] ?? "DevShield",
            audience: configuration["Auth:Audience"] ?? "DevShield.Api",
            claims: [new Claim("sub", grant.UserId.ToString()), new Claim("sid", grant.SessionId.ToString())],
            notBefore: now.UtcDateTime, expires: expiresAt.UtcDateTime,
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)),
                SecurityAlgorithms.HmacSha256));
        var access = Cookie(SameSiteMode.Lax);
        access.Expires = expiresAt;
        var refresh = Cookie(SameSiteMode.Strict);
        refresh.Expires = grant.ExpiresAt;
        context.Response.Cookies.Append(AccessCookie, new JwtSecurityTokenHandler().WriteToken(jwt), access);
        context.Response.Cookies.Append(RefreshCookie, grant.RefreshToken, refresh);
    }

    private static void DeleteSession(HttpContext context)
    {
        context.Response.Cookies.Delete(AccessCookie, Cookie(SameSiteMode.Lax));
        context.Response.Cookies.Delete(RefreshCookie, Cookie(SameSiteMode.Strict));
    }

    private static CookieOptions Cookie(SameSiteMode sameSite) => new()
    {
        Path = "/", Secure = true, HttpOnly = true, SameSite = sameSite, IsEssential = true
    };
}
