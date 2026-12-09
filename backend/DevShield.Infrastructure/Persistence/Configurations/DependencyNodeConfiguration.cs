using DevShield.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static DevShield.Infrastructure.Persistence.ConfigurationDefaults;

namespace DevShield.Infrastructure.Persistence.Configurations;

internal sealed class DependencyNodeConfiguration : IEntityTypeConfiguration<DependencyNode>
{
    public void Configure(EntityTypeBuilder<DependencyNode> builder)
    {
        ConfigureEntity(builder, "dependency_nodes");
        builder.Property(item => item.Label).HasMaxLength(600);
        builder.Property(item => item.Path).HasMaxLength(1000);
        builder.HasOne<Workspace>().WithMany()
            .HasForeignKey(item => item.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Repository>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.Property(item => item.NodeKey).HasMaxLength(512).IsRequired();
        builder.Property(item => item.Kind).HasMaxLength(80).IsRequired();
        builder.HasAlternateKey(item => new { item.WorkspaceId, item.RepositoryId, item.RepositoryScanId, item.Id });
        builder.HasIndex(item => new { item.RepositoryScanId, item.NodeKey }).IsUnique();
        builder.HasOne<RepositoryScan>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId, item.RepositoryScanId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.RepositoryId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CodeSymbol>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId, item.RepositoryScanId, item.CodeSymbolId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.RepositoryId, item.RepositoryScanId, item.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
