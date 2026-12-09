using DevShield.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static DevShield.Infrastructure.Persistence.ConfigurationDefaults;

namespace DevShield.Infrastructure.Persistence.Configurations;

internal sealed class PullRequestFileConfiguration : IEntityTypeConfiguration<PullRequestFile>
{
    public void Configure(EntityTypeBuilder<PullRequestFile> builder)
    {
        ConfigureEntity(builder, "pull_request_files");
        builder.HasOne<Workspace>().WithMany()
            .HasForeignKey(item => item.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Repository>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.Property(item => item.HeadSha).HasMaxLength(64).IsRequired();
        builder.Property(item => item.Path).HasMaxLength(2048).IsRequired();
        builder.Property(item => item.PreviousPath).HasMaxLength(2048);
        builder.Property(item => item.ChangeType).HasMaxLength(24).IsRequired();
        builder.HasIndex(item => new { item.PullRequestId, item.HeadSha, item.Path }).IsUnique();
        builder.HasOne<PullRequest>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId, item.PullRequestId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.RepositoryId, item.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
