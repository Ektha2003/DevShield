using DevShield.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static DevShield.Infrastructure.Persistence.ConfigurationDefaults;

namespace DevShield.Infrastructure.Persistence.Configurations;

internal sealed class ApiContractConfiguration : IEntityTypeConfiguration<ApiContract>
{
    public void Configure(EntityTypeBuilder<ApiContract> builder)
    {
        ConfigureEntity(builder, "api_contracts");
        builder.HasOne<Workspace>().WithMany()
            .HasForeignKey(item => item.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Repository>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.Property(item => item.Path).HasMaxLength(2048).IsRequired();
        builder.Property(item => item.Format).HasMaxLength(32).IsRequired();
        builder.Property(item => item.ContentHash).HasMaxLength(128).IsRequired();
        builder.HasIndex(item => new { item.RepositoryScanId, item.Path }).IsUnique();
        builder.HasOne<RepositoryScan>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId, item.RepositoryScanId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.RepositoryId, item.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
