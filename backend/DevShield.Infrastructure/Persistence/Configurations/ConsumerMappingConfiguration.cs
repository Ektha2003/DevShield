using DevShield.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static DevShield.Infrastructure.Persistence.ConfigurationDefaults;

namespace DevShield.Infrastructure.Persistence.Configurations;

internal sealed class ConsumerMappingConfiguration : IEntityTypeConfiguration<ConsumerMapping>
{
    public void Configure(EntityTypeBuilder<ConsumerMapping> builder)
    {
        ConfigureEntity(builder, "consumer_mappings");
        builder.Property(item => item.Method).HasMaxLength(10);
        builder.Property(item => item.Route).HasMaxLength(400);
        builder.Property(item => item.ConsumerPath).HasMaxLength(500);
        builder.HasOne<Repository>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Repository>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.ConsumerRepositoryId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(item => item.CreatedBy).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(item => new { item.WorkspaceId, item.RepositoryId, item.ConsumerRepositoryId,
            item.Method, item.Route, item.ConsumerPath }).IsUnique().HasFilter("removed_at_utc IS NULL");
        builder.ToTable(item => item.HasCheckConstraint("ck_consumer_mappings_distinct_repositories",
            "repository_id <> consumer_repository_id"));
    }
}
