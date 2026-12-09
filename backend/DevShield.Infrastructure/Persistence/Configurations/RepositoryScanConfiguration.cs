using DevShield.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static DevShield.Infrastructure.Persistence.ConfigurationDefaults;

namespace DevShield.Infrastructure.Persistence.Configurations;

internal sealed class RepositoryScanConfiguration : IEntityTypeConfiguration<RepositoryScan>
{
    public void Configure(EntityTypeBuilder<RepositoryScan> builder)
    {
        ConfigureEntity(builder, "repository_scans");
        builder.HasOne<Workspace>().WithMany()
            .HasForeignKey(item => item.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Repository>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.Property(item => item.CommitSha).HasMaxLength(64).IsRequired();
        builder.Property(item => item.AnalyzerVersion).HasMaxLength(80).IsRequired();
        builder.Property(item => item.CoverageJson).HasColumnType("jsonb");
        builder.Property(item => item.TreeSha).HasMaxLength(64);
        builder.Property(item => item.DefaultBranch).HasMaxLength(255);
        builder.Property(item => item.RepositoryOwner).HasMaxLength(100);
        builder.Property(item => item.RepositoryName).HasMaxLength(100);
        builder.HasOne<User>().WithMany().HasForeignKey(item => item.RequestedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(item => new { item.Status, item.RetryAtUtc, item.LeaseUntilUtc });
        builder.HasAlternateKey(item => new { item.WorkspaceId, item.RepositoryId, item.Id });
        builder.HasIndex(item => new { item.WorkspaceId, item.RepositoryId, item.CommitSha, item.AnalyzerVersion }).IsUnique();
        builder.HasIndex(item => new { item.Status, item.CreatedAtUtc });
        builder.Property<uint>("Version").IsRowVersion().HasColumnName("xmin");
    }
}
