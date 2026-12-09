using DevShield.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static DevShield.Infrastructure.Persistence.ConfigurationDefaults;

namespace DevShield.Infrastructure.Persistence.Configurations;

internal sealed class IntentRuleOverrideConfiguration : IEntityTypeConfiguration<IntentRuleOverride>
{
    public void Configure(EntityTypeBuilder<IntentRuleOverride> builder)
    {
        ConfigureEntity(builder, "intent_rule_overrides");
        builder.Property(item => item.HeadSha).HasMaxLength(64);
        builder.Property(item => item.RuleId).HasMaxLength(100);
        builder.Property(item => item.Path).HasMaxLength(1000);
        builder.Property(item => item.Reason).HasMaxLength(1000);
        builder.HasAlternateKey(item => new { item.WorkspaceId, item.RepositoryId, item.Id });
        builder.HasIndex(item => new { item.PullRequestId, item.HeadSha, item.PolicyRevision, item.RevokedAtUtc });
        builder.HasOne<PullRequest>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId, item.PullRequestId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.RepositoryId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<DevelopmentIntent>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId, item.DevelopmentIntentId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.RepositoryId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(item => item.CreatedBy).OnDelete(DeleteBehavior.Restrict);
    }
}
