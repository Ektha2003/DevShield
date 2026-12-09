using DevShield.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static DevShield.Infrastructure.Persistence.ConfigurationDefaults;

namespace DevShield.Infrastructure.Persistence.Configurations;

internal sealed class IntentScopeConfiguration : IEntityTypeConfiguration<IntentScope>
{
    public void Configure(EntityTypeBuilder<IntentScope> builder)
    {
        ConfigureEntity(builder, "intent_scopes");
        builder.HasOne<Workspace>().WithMany()
            .HasForeignKey(item => item.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Repository>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.Property(item => item.PathPattern).HasMaxLength(1024).IsRequired();
        builder.HasIndex(item => new { item.DevelopmentIntentId, item.PathPattern }).IsUnique();
        builder.HasOne<DevelopmentIntent>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId, item.DevelopmentIntentId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.RepositoryId, item.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
