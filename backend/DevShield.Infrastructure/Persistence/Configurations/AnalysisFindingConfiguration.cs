using DevShield.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static DevShield.Infrastructure.Persistence.ConfigurationDefaults;

namespace DevShield.Infrastructure.Persistence.Configurations;

internal sealed class AnalysisFindingConfiguration : IEntityTypeConfiguration<AnalysisFinding>
{
    public void Configure(EntityTypeBuilder<AnalysisFinding> builder)
    {
        ConfigureEntity(builder, "analysis_findings");
        builder.HasOne<Workspace>().WithMany()
            .HasForeignKey(item => item.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Repository>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.Property(item => item.Engine).HasMaxLength(40).IsRequired();
        builder.Property(item => item.RuleKey).HasMaxLength(100).IsRequired();
        builder.Property(item => item.Summary).HasMaxLength(2000).IsRequired();
        builder.Property(item => item.Path).HasMaxLength(2048);
        builder.Property(item => item.EvidenceJson).HasColumnType("jsonb");
        builder.Property(item => item.BaseSha).HasMaxLength(64);
        builder.Property(item => item.HeadSha).HasMaxLength(64);
        builder.Property(item => item.Remediation).HasMaxLength(1000);
        builder.Property(item => item.DetectionStatus).HasMaxLength(30);
        builder.HasOne<IntentRuleOverride>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId, item.OverrideId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.RepositoryId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(item => new { item.AnalysisRunId, item.Category, item.Severity });
        builder.HasOne<AnalysisRun>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId, item.AnalysisRunId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.RepositoryId, item.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
