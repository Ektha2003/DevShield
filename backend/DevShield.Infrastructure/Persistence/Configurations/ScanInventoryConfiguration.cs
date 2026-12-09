using DevShield.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static DevShield.Infrastructure.Persistence.ConfigurationDefaults;

namespace DevShield.Infrastructure.Persistence.Configurations;

internal sealed class RepositoryScanFileConfiguration : IEntityTypeConfiguration<RepositoryScanFile>
{
    public void Configure(EntityTypeBuilder<RepositoryScanFile> builder)
    {
        ConfigureEntity(builder, "repository_scan_files");
        builder.Property(item => item.Path).HasMaxLength(1000);
        builder.Property(item => item.Kind).HasMaxLength(30);
        builder.Property(item => item.BlobSha).HasMaxLength(64);
        builder.HasIndex(item => new { item.RepositoryScanId, item.Path }).IsUnique();
        builder.HasIndex(item => new { item.RepositoryScanId, item.Id });
        builder.HasOne<RepositoryScan>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId, item.RepositoryScanId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.RepositoryId, item.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class RepositoryScanEndpointConfiguration : IEntityTypeConfiguration<RepositoryScanEndpoint>
{
    public void Configure(EntityTypeBuilder<RepositoryScanEndpoint> builder)
    {
        ConfigureEntity(builder, "repository_scan_endpoints");
        builder.Property(item => item.Path).HasMaxLength(1000);
        builder.Property(item => item.Method).HasMaxLength(10);
        builder.Property(item => item.Route).HasMaxLength(500);
        builder.Property(item => item.EvidenceKind).HasMaxLength(20);
        builder.HasIndex(item => new { item.RepositoryScanId, item.Path, item.Method, item.Route }).IsUnique();
        builder.HasIndex(item => new { item.RepositoryScanId, item.Id });
        builder.HasOne<RepositoryScan>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId, item.RepositoryScanId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.RepositoryId, item.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
