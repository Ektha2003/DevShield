using System.Security.Claims;
using System.Text;
using System.Text.Json.Serialization;
using DevShield.Application;
using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace DevShield.Api;

internal static class ApiFoundation
{
    public static void AddDevShieldApi(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOpenApi("v1");
        services.ConfigureHttpJsonOptions(options =>
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        services.AddSignalR().AddJsonProtocol(options =>
            options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
            context.ProblemDetails.Extensions["traceId"] = context.HttpContext.TraceIdentifier);
        services.AddExceptionHandler<ApiExceptionHandler>();
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            foreach (var value in configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [])
            {
                if (System.Net.IPAddress.TryParse(value, out var address))
                {
                    options.KnownProxies.Add(address);
                }
            }
        });
        services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database", timeout: TimeSpan.FromSeconds(5));

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            var secret = configuration["Auth:SigningKey"];
            if (!string.IsNullOrEmpty(secret) && Encoding.UTF8.GetByteCount(secret) < 32)
            {
                throw new InvalidOperationException("Auth:SigningKey must contain at least 32 bytes.");
            }

            options.MapInboundClaims = false;
            options.IncludeErrorDetails = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = configuration["Auth:Issuer"] ?? "DevShield",
                ValidAudience = configuration["Auth:Audience"] ?? "DevShield.Api",
                IssuerSigningKey = string.IsNullOrEmpty(secret)
                    ? null : new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)),
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                ValidateIssuerSigningKey = true,
                ClockSkew = TimeSpan.FromSeconds(30)
            };
            options.Events = new JwtBearerEvents
            {
                OnMessageReceived = context =>
                {
                    if (!context.Request.Headers.ContainsKey("Authorization"))
                    {
                        context.Token = context.Request.Cookies[GitHubAuthRoutes.AccessCookie];
                    }

                    return Task.CompletedTask;
                },
                OnTokenValidated = async context =>
                {
                    var sessions = context.HttpContext.RequestServices.GetRequiredService<IGitHubSessionStore>();
                    if (!TryGetUserId(context.Principal, out var userId) ||
                        !Guid.TryParse(context.Principal?.FindFirstValue("sid"), out var sessionId) ||
                        !await sessions.IsActiveAsync(userId, sessionId, context.HttpContext.RequestAborted))
                    {
                        context.Fail("Inactive session.");
                    }
                }
            };
        });
        services.AddAuthorization();
    }

    public static void AddDevShieldJobs(
        this IServiceCollection services, IConfiguration configuration, IWebHostEnvironment environment)
    {
        if (!configuration.GetValue<bool>("Hangfire:Enabled"))
        {
            return;
        }

        var connection = configuration.GetConnectionString("Hangfire");
        if (string.IsNullOrWhiteSpace(connection))
        {
            throw new InvalidOperationException("ConnectionStrings:Hangfire is required when Hangfire is enabled.");
        }

        services.AddHangfire(options => options
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UsePostgreSqlStorage(storage => storage.UseNpgsqlConnection(connection),
                new PostgreSqlStorageOptions
                {
                    SchemaName = "hangfire",
                    PrepareSchemaIfNecessary = environment.IsDevelopment()
                }));
        services.AddHangfireServer(options => options.WorkerCount = 2);
    }

    public static void MapDevShieldApi(this WebApplication app)
    {
        app.MapHealthChecks("/health");
        if (app.Environment.IsDevelopment())
        {
            app.MapOpenApi();
        }

        var v1 = app.MapGroup("/api/v1/tenants/{workspaceId:guid}/repositories").RequireAuthorization();
        v1.MapGet("", ListRepositories)
            .WithName("ListRepositoriesV1")
            .Produces<Page<RepositorySummary>>()
            .ProducesValidationProblem();
        v1.MapGet("/{repositoryId:guid}/runs/{runId:guid}", FindRun)
            .WithName("GetAnalysisRunV1")
            .Produces<AnalysisRunSummary>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapHub<AnalysisHub>("/hubs/analysis", options => options.CloseOnAuthenticationExpiration = true)
            .RequireAuthorization();
    }

    private static async Task<IResult> ListRepositories(
        Guid workspaceId, Guid? cursor, int? pageSize, ClaimsPrincipal principal,
        IRepositoryCatalogService service, CancellationToken cancellationToken)
    {
        var size = pageSize ?? 25;
        if (size is < 1 or > RepositoryCatalogService.MaxPageSize)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["pageSize"] = ["Page size must be between 1 and 100."]
            });
        }

        if (!TryGetUserId(principal, out var userId))
        {
            return Results.Unauthorized();
        }

        return Results.Ok(await service.ListAsync(userId, workspaceId, cursor, size, cancellationToken));
    }

    private static async Task<IResult> FindRun(
        Guid workspaceId, Guid repositoryId, Guid runId, ClaimsPrincipal principal,
        IRepositoryCatalogService service, CancellationToken cancellationToken)
    {
        if (!TryGetUserId(principal, out var userId))
        {
            return Results.Unauthorized();
        }

        var result = await service.FindRunAsync(userId, workspaceId, repositoryId, runId, cancellationToken);
        return result is null ? Results.Problem(statusCode: StatusCodes.Status404NotFound) : Results.Ok(result);
    }

    internal static bool TryGetUserId(ClaimsPrincipal? principal, out Guid id) =>
        Guid.TryParse(principal?.FindFirstValue("sub"), out id) && id != Guid.Empty;
}

internal sealed class AnalysisHub(IRepositoryCatalogService service, IGitHubSessionStore sessions) : Hub
{
    public async Task<AnalysisRunSummary> GetRun(Guid workspaceId, Guid repositoryId, Guid runId)
    {
        if (ApiFoundation.TryGetUserId(Context.User, out var userId) &&
            Guid.TryParse(Context.User?.FindFirst("sid")?.Value, out var sessionId) &&
            await sessions.IsActiveAsync(userId, sessionId, Context.ConnectionAborted))
        {
            var run = await service.FindRunAsync(userId, workspaceId, repositoryId, runId, Context.ConnectionAborted);
            if (run is not null)
            {
                return run;
            }
        }

        throw new HubException("Analysis run was not found.");
    }
}

internal sealed class ApiExceptionHandler(
    IProblemDetailsService problems, ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        var status = exception switch
        {
            DbUpdateConcurrencyException => StatusCodes.Status409Conflict,
            DevShield.Application.IntentLock.IntentConflictException => StatusCodes.Status409Conflict,
            DevShield.Application.IntentLock.IntentValidationException => StatusCodes.Status400BadRequest,
            GitHubAuthorizationException => StatusCodes.Status403Forbidden,
            GitHubUnavailableException => StatusCodes.Status503ServiceUnavailable,
            _ => StatusCodes.Status500InternalServerError
        };
        if (exception is GitHubUnavailableException { RetryAfter: { } retryAfter })
        {
            context.Response.Headers.RetryAfter =
                Math.Ceiling(retryAfter.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        logger.LogWarning("Request {TraceId} failed with {ErrorType} and HTTP {StatusCode}",
            context.TraceIdentifier, exception.GetType().Name, status);

        context.Response.StatusCode = status;
        return await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails
            {
                Status = status,
                Detail = exception is MissingGitHubSettingException or DevShield.Application.IntentLock.IntentValidationException or
                    DevShield.Application.IntentLock.IntentConflictException ? exception.Message : null,
                Title = status switch
                {
                    409 => "Concurrent update",
                    400 => "Invalid IntentLock request",
                    403 => "GitHub operation was denied",
                    503 => "GitHub integration is unavailable",
                    _ => "Unexpected server error"
                }
            }
        });
    }
}
