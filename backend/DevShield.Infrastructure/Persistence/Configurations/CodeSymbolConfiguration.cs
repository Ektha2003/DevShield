using DevShield.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static DevShield.Infrastructure.Persistence.ConfigurationDefaults;

namespace DevShield.Infrastructure.Persistence.Configurations;

internal sealed class CodeSymbolConfiguration : IEntityTypeConfiguration<CodeSymbol>
{
    public void Configure(EntityTypeBuilder<CodeSymbol> builder)
    {
        ConfigureEntity(builder, "code_symbols");
        builder.Property(item => item.Name).HasMaxLength(400);
        builder.Property(item => item.EvidenceKind).HasMaxLength(20);
        builder.HasOne<Workspace>().WithMany()
            .HasForeignKey(item => item.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Repository>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.Property(item => item.SymbolKey).HasMaxLength(512).IsRequired();
        builder.Property(item => item.Path).HasMaxLength(2048).IsRequired();
        builder.Property(item => item.Kind).HasMaxLength(80).IsRequired();
        builder.HasAlternateKey(item => new { item.WorkspaceId, item.RepositoryId, item.RepositoryScanId, item.Id });
        builder.HasIndex(item => new { item.RepositoryScanId, item.SymbolKey }).IsUnique();
        builder.HasOne<RepositoryScan>().WithMany()
            .HasForeignKey(item => new { item.WorkspaceId, item.RepositoryId, item.RepositoryScanId })
            .HasPrincipalKey(item => new { item.WorkspaceId, item.RepositoryId, item.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
