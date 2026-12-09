using DevShield.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static DevShield.Infrastructure.Persistence.ConfigurationDefaults;

namespace DevShield.Infrastructure.Persistence.Configurations;

internal sealed class DependencyEdgeConfiguration : IEntityTypeConfiguration<DependencyEdge>
{
    public void Configure(EntityTypeBuilder<DependencyEdge> builder)
    {
        ConfigureEntity(builder, "dependency_edges");
        builder.Property(item => item.EvidenceKind).HasMaxLength(20);
        builder.HasOne<Workspace>().WithMany()
            .HasForeignKey(item => item.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Repository>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.Property(item => item.Kind).HasMaxLength(80).IsRequired();
        builder.HasIndex(item => new { item.RepositoryScanId, item.SourceNodeId, item.TargetNodeId, item.Kind }).IsUnique();
        builder.HasIndex(item => new { item.RepositoryScanId, item.TargetNodeId });
        builder.HasOne<DependencyNode>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId, item.RepositoryScanId, item.SourceNodeId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.RepositoryId, item.RepositoryScanId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<DependencyNode>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId, item.RepositoryScanId, item.TargetNodeId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.RepositoryId, item.RepositoryScanId, item.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
