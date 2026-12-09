using DevShield.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static DevShield.Infrastructure.Persistence.ConfigurationDefaults;

namespace DevShield.Infrastructure.Persistence.Configurations;

internal sealed class RepositoryConfiguration : IEntityTypeConfiguration<Repository>
{
    public void Configure(EntityTypeBuilder<Repository> builder)
    {
        ConfigureEntity(builder, "repositories");
        builder.HasOne<Workspace>().WithMany()
            .HasForeignKey(item => item.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(item => item.FullName).HasMaxLength(255).IsRequired();
        builder.Property(item => item.DefaultBranch).HasMaxLength(255).IsRequired();
        builder.HasAlternateKey(item => new { item.WorkspaceId, item.Id });
        builder.HasIndex(item => new { item.WorkspaceId, item.GitHubRepositoryId }).IsUnique();
        builder.HasOne<GitHubInstallation>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.GitHubInstallationId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.Property<uint>("Version").IsRowVersion().HasColumnName("xmin");
        builder.ToTable(table => table.HasCheckConstraint("ck_repositories_provider_id", "github_repository_id > 0"));
    }
}
