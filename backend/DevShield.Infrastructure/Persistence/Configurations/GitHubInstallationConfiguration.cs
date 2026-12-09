using DevShield.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static DevShield.Infrastructure.Persistence.ConfigurationDefaults;

namespace DevShield.Infrastructure.Persistence.Configurations;

internal sealed class GitHubInstallationConfiguration : IEntityTypeConfiguration<GitHubInstallation>
{
    public void Configure(EntityTypeBuilder<GitHubInstallation> builder)
    {
        ConfigureEntity(builder, "github_installations");
        builder.HasOne<Workspace>().WithMany()
            .HasForeignKey(item => item.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(item => item.AccountLogin).HasMaxLength(100).IsRequired();
        builder.HasIndex(item => item.GitHubInstallationId).IsUnique();
        builder.HasAlternateKey(item => new { item.WorkspaceId, item.Id });
        builder.ToTable(table => table.HasCheckConstraint("ck_github_installations_provider_ids", "github_installation_id > 0 AND github_account_id > 0"));
    }
}
