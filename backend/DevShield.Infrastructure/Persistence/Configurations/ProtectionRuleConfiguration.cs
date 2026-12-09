using DevShield.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static DevShield.Infrastructure.Persistence.ConfigurationDefaults;

namespace DevShield.Infrastructure.Persistence.Configurations;

internal sealed class ProtectionRuleConfiguration : IEntityTypeConfiguration<ProtectionRule>
{
    public void Configure(EntityTypeBuilder<ProtectionRule> builder)
    {
        ConfigureEntity(builder, "protection_rules");
        builder.HasOne<Workspace>().WithMany()
            .HasForeignKey(item => item.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Repository>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.Property(item => item.RuleKey).HasMaxLength(100).IsRequired();
        builder.Property(item => item.ConfigurationJson).HasColumnType("jsonb").IsRequired();
        builder.Property(item => item.Title).HasMaxLength(160);
        builder.HasIndex(item => new { item.WorkspaceId, item.RepositoryId, item.PolicyRevision, item.RuleKey }).IsUnique();
    }
}
