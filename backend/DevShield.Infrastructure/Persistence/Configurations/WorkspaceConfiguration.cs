using DevShield.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static DevShield.Infrastructure.Persistence.ConfigurationDefaults;

namespace DevShield.Infrastructure.Persistence.Configurations;

internal sealed class WorkspaceConfiguration : IEntityTypeConfiguration<Workspace>
{
    public void Configure(EntityTypeBuilder<Workspace> builder)
    {
        ConfigureEntity(builder, "workspaces");
        builder.HasOne<User>().WithMany().HasForeignKey(item => item.PersonalOwnerId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(item => item.PersonalOwnerId).IsUnique();
        builder.Property(item => item.Name).HasMaxLength(200).IsRequired();
        builder.Property<uint>("Version").IsRowVersion().HasColumnName("xmin");
    }
}
