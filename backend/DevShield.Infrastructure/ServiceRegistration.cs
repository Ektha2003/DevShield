using DevShield.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DevShield.Infrastructure;

public static class ServiceRegistration
{
    public static IServiceCollection AddDevShieldPersistence(this IServiceCollection services, string? connectionString)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddDbContext<ApplicationDbContext>(options => options.UseNpgsql(connectionString));
        services.AddScoped<IUnitOfWork>(provider => provider.GetRequiredService<ApplicationDbContext>());
        services.AddScoped<IRepositoryCatalog, RepositoryCatalog>();
        services.AddScoped<IRepositoryCatalogService, RepositoryCatalogService>();
        return services;
    }
}
