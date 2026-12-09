using DevShield.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static DevShield.Infrastructure.Persistence.ConfigurationDefaults;

namespace DevShield.Infrastructure.Persistence.Configurations;

internal sealed class DevelopmentIntentConfiguration : IEntityTypeConfiguration<DevelopmentIntent>
{
    public void Configure(EntityTypeBuilder<DevelopmentIntent> builder)
    {
        ConfigureEntity(builder, "development_intents");
        builder.HasOne<Workspace>().WithMany()
            .HasForeignKey(item => item.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Repository>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.Property(item => item.Rationale).HasMaxLength(4000).IsRequired();
        builder.HasAlternateKey(item => new { item.WorkspaceId, item.RepositoryId, item.Id });
        builder.Property(item => item.Title).HasMaxLength(160);
        builder.Property(item => item.TargetBranch).HasMaxLength(255);
        builder.Property(item => item.DefinitionJson).HasColumnType("jsonb");
        builder.HasIndex(item => new { item.RepositoryId, item.IntentKey, item.Revision }).IsUnique();
        builder.HasIndex(item => new { item.PullRequestId, item.Status });
        builder.HasOne<PullRequest>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId, item.PullRequestId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.RepositoryId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany()
            .HasForeignKey(item => item.AuthorUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany()
            .HasForeignKey(item => item.ApprovedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.Property<uint>("Version").IsRowVersion().HasColumnName("xmin");
        builder.ToTable(table => table.HasCheckConstraint("ck_development_intents_revision", "revision > 0"));
    }
}
