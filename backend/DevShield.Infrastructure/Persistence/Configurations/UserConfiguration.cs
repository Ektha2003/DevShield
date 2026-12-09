using DevShield.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static DevShield.Infrastructure.Persistence.ConfigurationDefaults;

namespace DevShield.Infrastructure.Persistence.Configurations;

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        ConfigureEntity(builder, "users");
        builder.Property(item => item.Login).HasMaxLength(100).IsRequired();
        builder.Property(item => item.DisplayName).HasMaxLength(200);
        builder.HasIndex(item => item.GitHubUserId).IsUnique();
        builder.ToTable(table => table.HasCheckConstraint("ck_users_provider_id", "github_user_id > 0"));
    }
}
