using DevShield.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static DevShield.Infrastructure.Persistence.ConfigurationDefaults;

namespace DevShield.Infrastructure.Persistence.Configurations;

internal sealed class AnalysisRunConfiguration : IEntityTypeConfiguration<AnalysisRun>
{
    public void Configure(EntityTypeBuilder<AnalysisRun> builder)
    {
        ConfigureEntity(builder, "analysis_runs");
        builder.HasOne<Workspace>().WithMany()
            .HasForeignKey(item => item.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Repository>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.Property(item => item.BaseSha).HasMaxLength(64).IsRequired();
        builder.Property(item => item.HeadSha).HasMaxLength(64).IsRequired();
        builder.Property(item => item.AnalyzerVersion).HasMaxLength(80).IsRequired();
        builder.Property(item => item.InputFingerprint).HasMaxLength(128).IsRequired();
        builder.Property(item => item.MergeBaseSha).HasMaxLength(64);
        builder.Property(item => item.IntentVerdict).HasMaxLength(24);
        builder.Property(item => item.IntentInputsJson).HasColumnType("jsonb");
        builder.Property(item => item.IntentEvidenceJson).HasColumnType("jsonb");
        builder.Property(item => item.ImpactInputsJson).HasColumnType("jsonb");
        builder.Property(item => item.ImpactResultJson).HasColumnType("jsonb");
        builder.Property(item => item.PipelineInputsJson).HasColumnType("jsonb");
        builder.Property(item => item.PipelineInputKey).HasMaxLength(128);
        builder.Property(item => item.PipelineSummaryJson).HasColumnType("jsonb");
        builder.Property(item => item.CheckState).HasMaxLength(30);
        builder.HasIndex(item => new { item.AnalyzerVersion, item.CheckRetryAtUtc, item.CheckState });
        builder.HasIndex(item => new { item.AnalyzerVersion, item.Status, item.LeaseUntilUtc });
        builder.HasAlternateKey(item => new { item.WorkspaceId, item.RepositoryId, item.Id });
        builder.HasIndex(item => new { item.PullRequestId, item.InputFingerprint }).IsUnique();
        builder.HasIndex(item => new { item.WorkspaceId, item.RepositoryId, item.CreatedAtUtc });
        builder.HasIndex(item => new { item.Status, item.CreatedAtUtc });
        builder.HasOne<PullRequest>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId, item.PullRequestId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.RepositoryId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<DevelopmentIntent>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId, item.DevelopmentIntentId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.RepositoryId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.Property<uint>("Version").IsRowVersion().HasColumnName("xmin");
    }
}
