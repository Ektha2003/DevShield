using DevShield.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static DevShield.Infrastructure.Persistence.ConfigurationDefaults;

namespace DevShield.Infrastructure.Persistence.Configurations;

internal sealed class BehaviourSnapshotConfiguration : IEntityTypeConfiguration<BehaviourSnapshot>
{
    public void Configure(EntityTypeBuilder<BehaviourSnapshot> builder)
    {
        ConfigureEntity(builder, "behaviour_snapshots");
        builder.HasOne<Workspace>().WithMany()
            .HasForeignKey(item => item.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Repository>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.Property(item => item.RuleKey).HasMaxLength(100).IsRequired();
        builder.Property(item => item.EvidenceJson).HasColumnType("jsonb").IsRequired();
        builder.HasIndex(item => new { item.RepositoryScanId, item.RuleKey }).IsUnique();
        builder.HasOne<RepositoryScan>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId, item.RepositoryScanId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.RepositoryId, item.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
