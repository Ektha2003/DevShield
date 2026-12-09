using DevShield.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static DevShield.Infrastructure.Persistence.ConfigurationDefaults;

namespace DevShield.Infrastructure.Persistence.Configurations;

internal sealed class RepositoryGrantConfiguration : IEntityTypeConfiguration<RepositoryGrant>
{
    public void Configure(EntityTypeBuilder<RepositoryGrant> builder)
    {
        ConfigureEntity(builder, "repository_grants");
        builder.HasOne<Workspace>().WithMany()
            .HasForeignKey(item => item.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Repository>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(item => new { item.WorkspaceId, item.RepositoryId, item.UserId }).IsUnique();
        builder.HasOne<WorkspaceMember>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.UserId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.UserId }).OnDelete(DeleteBehavior.Restrict);
    }
}
