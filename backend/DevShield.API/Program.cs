using DevShield.Api;
using DevShield.Infrastructure;
using DevShield.Infrastructure.Pipeline;
using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.EntityFrameworkCore;

var command = args is ["migrate"] or ["seed"] or ["publish-check", ..] ? args[0] : null;
var builder = WebApplication.CreateBuilder(command is null ? args : []);
if (command == "publish-check") builder.Logging.ClearProviders();
var connectionString = builder.Configuration.GetConnectionString("DevShield");
builder.Services.AddDevShieldPersistence(connectionString);
builder.Services.AddDevShieldApi(builder.Configuration);
builder.Services.AddGitHubIntegration();
builder.Services.AddRepositoryScanning(builder.Configuration);
builder.Services.AddIntentLock();
builder.Services.AddCodeRipple();
builder.Services.AddPipeline(builder.Configuration);
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
if (command is null)
{
    builder.Services.AddDevShieldJobs(builder.Configuration, builder.Environment);
}

var app = builder.Build();
if (command is null && builder.Configuration.GetValue<bool>("Database:ApplyMigrationsOnStartup"))
{
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        throw new InvalidOperationException(
            "ConnectionStrings:DevShield is required when Database:ApplyMigrationsOnStartup is enabled.");
    }

    await using var migrationScope = app.Services.CreateAsyncScope();
    var database = migrationScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    var logger = migrationScope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    logger.LogInformation("Applying pending database migrations before starting the API.");
    using var migrationTimeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
    using var migrationCancellation = CancellationTokenSource.CreateLinkedTokenSource(
        migrationTimeout.Token, app.Lifetime.ApplicationStopping);
    await database.Database.MigrateAsync(migrationCancellation.Token);
}

if (command is not null)
{
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        throw new InvalidOperationException("ConnectionStrings:DevShield is required.");
    }

    await using var scope = app.Services.CreateAsyncScope();
    var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(2));
    if (command == "publish-check")
    {
        if (args.Length != 6 || !Guid.TryParseExact(args[1], "D", out var analysisId) ||
            !long.TryParse(args[2], out var repository) || !int.TryParse(args[3], out var pull))
        {
            Console.Error.WriteLine("Expected publish-check ANALYSIS_ID GITHUB_REPO_ID PR_NUMBER BASE_SHA HEAD_SHA");
            Environment.ExitCode = 2;
            return;
        }
        cancellation.CancelAfter(TimeSpan.FromSeconds(45));
        try
        {
            var publisher = scope.ServiceProvider.GetRequiredService<PipelineCheckPublisher>();
            if (await publisher.PublishOnceAsync(analysisId, repository, pull, args[4], args[5], cancellation.Token))
            {
                Console.WriteLine("Published the selected analysis.");
                return;
            }
            Console.Error.WriteLine("Check refused. Verify scope, current revisions, approval and publication state.");
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Publication could not be confirmed ({error.GetType().Name}). Inspect GitHub before retrying.");
        }
        Environment.ExitCode = 1;
    }
    else if (command == "migrate")
    {
        await database.Database.MigrateAsync(cancellation.Token);
        if (app.Configuration.GetValue<bool>("Hangfire:Enabled"))
        {
            var connection = app.Configuration.GetConnectionString("Hangfire")
                ?? throw new InvalidOperationException("ConnectionStrings:Hangfire is required for job storage.");
            // Production workers rely on the one-shot migrator to provision their schema.
            GlobalConfiguration.Configuration.UsePostgreSqlStorage(storage => storage.UseNpgsqlConnection(connection),
                new PostgreSqlStorageOptions { SchemaName = "hangfire", PrepareSchemaIfNecessary = true });
            using var storage = JobStorage.Current.GetConnection();
        }
    }
    else if (app.Environment.IsDevelopment())
    {
        await DevelopmentSample.SeedAsync(database, cancellation.Token);
    }
    else
    {
        throw new InvalidOperationException("Sample data is available only in Development.");
    }

    return;
}

app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/hubs") &&
        context.Request.Headers.TryGetValue("Origin", out var origin) &&
        !GitHubAuthRoutes.IsAllowedOrigin(origin.ToString(), app.Configuration))
    {
        await Results.Problem(statusCode: 403).ExecuteAsync(context);
        return;
    }

    await next(context);
});
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.MapDevShieldApi();
app.MapGitHubIntegration();
app.MapRepositoryScanning();
app.MapIntentLock();
app.MapCodeRipple();
app.MapPipeline();
if (app.Configuration.GetValue<bool>("Hangfire:Enabled"))
{
    app.Services.GetRequiredService<IRecurringJobManager>().AddOrUpdate<GitHubDeliveryJob>(
        GitHubDeliveryJob.JobId, job => job.DrainAsync(CancellationToken.None), Cron.Minutely);
    app.Services.GetRequiredService<IRecurringJobManager>().AddOrUpdate<RepositoryScanJob>(
        RepositoryScanJob.JobId, job => job.DrainAsync(CancellationToken.None), Cron.Minutely);
    app.Services.GetRequiredService<IRecurringJobManager>().AddOrUpdate<IntentLockJob>(
        IntentLockJob.JobId, job => job.DrainAsync(CancellationToken.None), Cron.Minutely);
    app.Services.GetRequiredService<IRecurringJobManager>().AddOrUpdate<CodeRippleJob>(
        CodeRippleJob.JobId, job => job.DrainAsync(CancellationToken.None), Cron.Minutely);
    app.Services.GetRequiredService<IRecurringJobManager>().AddOrUpdate<PipelineJob>(
        PipelineJob.JobId, job => job.DrainAsync(CancellationToken.None), Cron.Minutely);
    app.Services.GetRequiredService<IRecurringJobManager>().AddOrUpdate<PipelineJob>(
        "unified-pr-check-publication", job => job.PublishPendingAsync(CancellationToken.None), Cron.Minutely);
}
await app.RunAsync();

public partial class Program;
