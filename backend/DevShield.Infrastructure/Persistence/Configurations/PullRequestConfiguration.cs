using DevShield.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static DevShield.Infrastructure.Persistence.ConfigurationDefaults;

namespace DevShield.Infrastructure.Persistence.Configurations;

internal sealed class PullRequestConfiguration : IEntityTypeConfiguration<PullRequest>
{
    public void Configure(EntityTypeBuilder<PullRequest> builder)
    {
        ConfigureEntity(builder, "pull_requests");
        builder.Property(item => item.BaseBranch).HasMaxLength(255);
        builder.HasOne<Workspace>().WithMany()
            .HasForeignKey(item => item.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Repository>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.Property(item => item.Title).HasMaxLength(500).IsRequired();
        builder.Property(item => item.BaseSha).HasMaxLength(64).IsRequired();
        builder.Property(item => item.HeadSha).HasMaxLength(64).IsRequired();
        builder.HasAlternateKey(item => new { item.WorkspaceId, item.RepositoryId, item.Id });
        builder.HasIndex(item => new { item.WorkspaceId, item.RepositoryId, item.Number }).IsUnique();
        builder.HasIndex(item => new { item.WorkspaceId, item.RepositoryId, item.UpdatedAtUtc });
        builder.Property<uint>("Version").IsRowVersion().HasColumnName("xmin");
        builder.ToTable(table => table.HasCheckConstraint("ck_pull_requests_number", "number > 0"));
    }
}
