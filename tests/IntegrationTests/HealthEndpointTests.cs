using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Configuration;

namespace DevShield.IntegrationTests;

public sealed class HealthEndpointTests
{
    [Theory]
    [InlineData(HealthStatus.Healthy, HttpStatusCode.OK, "Healthy")]
    [InlineData(HealthStatus.Unhealthy, HttpStatusCode.ServiceUnavailable, "Unhealthy")]
    public async Task HealthReturnsStatusWithoutDependencyDetails(
        HealthStatus status, HttpStatusCode expectedCode, string expectedBody)
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["Hangfire:Enabled"] = "false", ["Database:ApplyMigrationsOnStartup"] = "false" }));
            host.ConfigureServices(services =>
                services.PostConfigure<HealthCheckServiceOptions>(options =>
                {
                    options.Registrations.Clear();
                    options.Registrations.Add(new HealthCheckRegistration("fixture",
                        _ => new FixedHealthCheck(status), null, null));
                }));
        });

        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/health");

        Assert.Equal(expectedCode, response.StatusCode);
        Assert.Equal(expectedBody, await response.Content.ReadAsStringAsync());
    }

    private sealed class FixedHealthCheck(HealthStatus status) : IHealthCheck
    {
        public Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context, CancellationToken cancellationToken) =>
            Task.FromResult(new HealthCheckResult(status, "private dependency detail"));
    }
}
