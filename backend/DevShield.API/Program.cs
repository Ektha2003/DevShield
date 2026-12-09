using DevShield.Infrastructure;
using Microsoft.EntityFrameworkCore;

var migrate = args is ["migrate"];
var builder = WebApplication.CreateBuilder(migrate ? [] : args);
builder.Services.AddProblemDetails();
var connectionString = builder.Configuration.GetConnectionString("DevShield");
builder.Services.AddDbContext<DevShieldDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database", timeout: TimeSpan.FromSeconds(5));

var app = builder.Build();

if (migrate)
{
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        throw new InvalidOperationException("ConnectionStrings:DevShield is required for migrations.");
    }

    await using var scope = app.Services.CreateAsyncScope();
    var database = scope.ServiceProvider.GetRequiredService<DevShieldDbContext>();
    await database.Database.MigrateAsync();
    return;
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.MapHealthChecks("/health");
await app.RunAsync();

public partial class Program;
