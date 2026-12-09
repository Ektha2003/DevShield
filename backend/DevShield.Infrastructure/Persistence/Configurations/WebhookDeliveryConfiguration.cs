using DevShield.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static DevShield.Infrastructure.Persistence.ConfigurationDefaults;

namespace DevShield.Infrastructure.Persistence.Configurations;

internal sealed class WebhookDeliveryConfiguration : IEntityTypeConfiguration<WebhookDelivery>
{
    public void Configure(EntityTypeBuilder<WebhookDelivery> builder)
    {
        ConfigureEntity(builder, "webhook_deliveries");
        builder.Property(item => item.EventMetadataJson).HasColumnType("jsonb");
        builder.Property(item => item.FailureCode).HasMaxLength(40);
        builder.HasIndex(item => new { item.ProcessedAtUtc, item.NextAttemptAtUtc, item.CreatedAtUtc });
        builder.HasOne<Workspace>().WithMany()
            .HasForeignKey(item => item.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(item => item.DeliveryId).HasMaxLength(128).IsRequired();
        builder.Property(item => item.EventType).HasMaxLength(100).IsRequired();
        builder.HasIndex(item => item.DeliveryId).IsUnique();
        builder.HasIndex(item => new { item.ProcessedAtUtc, item.CreatedAtUtc });
        builder.HasOne<GitHubInstallation>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.GitHubInstallationId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Repository>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.Property<uint>("Version").IsRowVersion().HasColumnName("xmin");
    }
}
