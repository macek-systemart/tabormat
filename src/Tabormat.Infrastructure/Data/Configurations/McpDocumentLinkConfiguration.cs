using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class McpDocumentLinkConfiguration : IEntityTypeConfiguration<McpDocumentLink>
{
    public void Configure(EntityTypeBuilder<McpDocumentLink> builder)
    {
        builder.ToTable("McpDocumentLinks");

        builder.HasKey(l => l.Id);

        // SHA-256, hexadecimal. Every redemption of a presented token goes through this unique index.
        builder.Property(l => l.TokenHash)
            .IsRequired()
            .HasMaxLength(64);

        builder.HasIndex(l => l.TokenHash)
            .IsUnique();

        builder.Property(l => l.Kind)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(30);

        builder.Property(l => l.CreatedAt)
            .IsRequired();

        builder.Property(l => l.ExpiresAt)
            .IsRequired();

        // The link dies with its grant (a disconnected application leaves no link behind).
        builder.HasOne(l => l.Grant)
            .WithMany()
            .HasForeignKey(l => l.GrantId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(l => l.GrantId);

        // The cleanup deletes the links that have expired.
        builder.HasIndex(l => l.ExpiresAt);
    }
}
