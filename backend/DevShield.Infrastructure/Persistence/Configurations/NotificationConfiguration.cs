using DevShield.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static DevShield.Infrastructure.Persistence.ConfigurationDefaults;

namespace DevShield.Infrastructure.Persistence.Configurations;

internal sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        ConfigureEntity(builder, "notifications");
        builder.HasOne<Workspace>().WithMany()
            .HasForeignKey(item => item.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(item => item.Kind).HasMaxLength(80).IsRequired();
        builder.Property(item => item.Message).HasMaxLength(1000).IsRequired();
        builder.HasIndex(item => new { item.WorkspaceId, item.UserId, item.ReadAtUtc, item.CreatedAtUtc });
        builder.HasOne<WorkspaceMember>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.UserId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.UserId }).OnDelete(DeleteBehavior.Restrict);
    }
}
