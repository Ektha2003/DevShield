using DevShield.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static DevShield.Infrastructure.Persistence.ConfigurationDefaults;

namespace DevShield.Infrastructure.Persistence.Configurations;

internal sealed class RegressionTestRunConfiguration : IEntityTypeConfiguration<RegressionTestRun>
{
    public void Configure(EntityTypeBuilder<RegressionTestRun> builder)
    {
        ConfigureEntity(builder, "regression_test_runs");
        builder.HasOne<Workspace>().WithMany()
            .HasForeignKey(item => item.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Repository>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.Property(item => item.TestedSha).HasMaxLength(64).IsRequired();
        builder.HasAlternateKey(item => new { item.WorkspaceId, item.RepositoryId, item.Id });
        builder.HasIndex(item => new { item.AnalysisRunId, item.GitHubRunId, item.Attempt }).IsUnique();
        builder.HasOne<AnalysisRun>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId, item.AnalysisRunId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.RepositoryId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.ToTable(table => table.HasCheckConstraint("ck_regression_test_runs_attempt", "attempt > 0"));
    }
}
