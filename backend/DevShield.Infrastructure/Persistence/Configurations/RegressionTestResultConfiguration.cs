using DevShield.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static DevShield.Infrastructure.Persistence.ConfigurationDefaults;

namespace DevShield.Infrastructure.Persistence.Configurations;

internal sealed class RegressionTestResultConfiguration : IEntityTypeConfiguration<RegressionTestResult>
{
    public void Configure(EntityTypeBuilder<RegressionTestResult> builder)
    {
        ConfigureEntity(builder, "regression_test_results");
        builder.Property(item => item.ArtifactJson).HasColumnType("jsonb");
        builder.HasOne<Workspace>().WithMany()
            .HasForeignKey(item => item.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Repository>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.Property(item => item.JobName).HasMaxLength(255).IsRequired();
        builder.HasIndex(item => new { item.RegressionTestRunId, item.GitHubJobId }).IsUnique();
        builder.HasOne<RegressionTestRun>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId, item.RegressionTestRunId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.RepositoryId, item.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
