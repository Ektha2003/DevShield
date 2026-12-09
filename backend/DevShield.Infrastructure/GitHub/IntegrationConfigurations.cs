using DevShield.Domain;
using DevShield.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DevShield.Infrastructure.GitHub;

internal sealed class GitHubChallengeConfiguration : IEntityTypeConfiguration<GitHubChallenge>
{
    public void Configure(EntityTypeBuilder<GitHubChallenge> builder)
    {
        ConfigurationDefaults.ConfigureEntity(builder, "github_challenges");
        builder.Property(item => item.StateHash).HasMaxLength(64);
        builder.Property(item => item.BrowserHash).HasMaxLength(64);
        builder.Property(item => item.Purpose).HasMaxLength(20);
        builder.HasIndex(item => item.StateHash).IsUnique();
        builder.HasIndex(item => item.ExpiresAtUtc);
    }
}

internal sealed class WorkflowRunObservationConfiguration : IEntityTypeConfiguration<WorkflowRunObservation>
{
    public void Configure(EntityTypeBuilder<WorkflowRunObservation> builder)
    {
        ConfigurationDefaults.ConfigureEntity(builder, "workflow_run_observations");
        builder.Property(item => item.HeadSha).HasMaxLength(64);
        builder.Property(item => item.Status).HasMaxLength(24);
        builder.Property(item => item.Conclusion).HasMaxLength(30);
        builder.HasIndex(item => new { item.RepositoryId, item.ProviderRunId, item.Attempt }).IsUnique();
        builder.HasOne<Repository>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
