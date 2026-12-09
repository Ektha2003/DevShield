using DevShield.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static DevShield.Infrastructure.Persistence.ConfigurationDefaults;

namespace DevShield.Infrastructure.Persistence.Configurations;

internal sealed class GitHubCheckRunConfiguration : IEntityTypeConfiguration<GitHubCheckRun>
{
    public void Configure(EntityTypeBuilder<GitHubCheckRun> builder)
    {
        ConfigureEntity(builder, "github_check_runs");
        builder.HasOne<Workspace>().WithMany()
            .HasForeignKey(item => item.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Repository>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.Property(item => item.HeadSha).HasMaxLength(64).IsRequired();
        builder.Property(item => item.Engine).HasMaxLength(40).IsRequired();
        builder.HasIndex(item => new { item.RepositoryId, item.HeadSha, item.Engine }).IsUnique();
        builder.HasIndex(item => new { item.RepositoryId, item.GitHubCheckRunId }).IsUnique();
        builder.HasOne<AnalysisRun>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId, item.AnalysisRunId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.RepositoryId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.Property<uint>("Version").IsRowVersion().HasColumnName("xmin");
    }
}
