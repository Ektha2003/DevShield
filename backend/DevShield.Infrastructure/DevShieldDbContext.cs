using DevShield.Domain;
using Microsoft.EntityFrameworkCore;

namespace DevShield.Infrastructure;

public sealed class DevShieldDbContext(DbContextOptions<DevShieldDbContext> options) : DbContext(options)
{
    public DbSet<Tenant> Tenants => Set<Tenant>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var tenant = modelBuilder.Entity<Tenant>();
        tenant.ToTable("tenants");
        tenant.HasKey(item => item.Id);
        tenant.Property(item => item.Id).HasColumnName("id");
        tenant.Property(item => item.Name).HasColumnName("name").HasMaxLength(200).IsRequired();
        tenant.Property(item => item.CreatedAt).HasColumnName("created_at");
    }
}
