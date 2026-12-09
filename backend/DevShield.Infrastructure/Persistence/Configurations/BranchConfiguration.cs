using DevShield.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static DevShield.Infrastructure.Persistence.ConfigurationDefaults;

namespace DevShield.Infrastructure.Persistence.Configurations;

internal sealed class BranchConfiguration : IEntityTypeConfiguration<Branch>
{
    public void Configure(EntityTypeBuilder<Branch> builder)
    {
        ConfigureEntity(builder, "branches");
        builder.HasOne<Workspace>().WithMany()
            .HasForeignKey(item => item.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Repository>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.Property(item => item.Name).HasMaxLength(255).IsRequired();
        builder.Property(item => item.HeadSha).HasMaxLength(64).IsRequired();
        builder.HasIndex(item => new { item.WorkspaceId, item.RepositoryId, item.Name }).IsUnique();
        builder.Property<uint>("Version").IsRowVersion().HasColumnName("xmin");
    }
}
