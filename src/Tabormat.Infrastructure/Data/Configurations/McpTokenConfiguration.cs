using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class McpTokenConfiguration : IEntityTypeConfiguration<McpToken>
{
    public void Configure(EntityTypeBuilder<McpToken> builder)
    {
        builder.ToTable("McpTokens");

        builder.HasKey(t => t.Id);

        builder.Property(t => t.Type)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(10);

        // SHA-256, hexadecimal. Every lookup of a presented token goes through this unique index.
        builder.Property(t => t.TokenHash)
            .IsRequired()
            .HasMaxLength(64);

        builder.HasIndex(t => t.TokenHash)
            .IsUnique();

        builder.Property(t => t.CreatedAt)
            .IsRequired();

        builder.Property(t => t.ExpiresAt)
            .IsRequired();

        builder.Property(t => t.RedirectUri)
            .HasMaxLength(OAuthAuthorizationRequest.RedirectUriMaxLength);

        builder.Property(t => t.CodeChallenge)
            .HasMaxLength(128);

        builder.HasOne(t => t.Grant)
            .WithMany(g => g.Tokens)
            .HasForeignKey(t => t.GrantId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(t => t.GrantId);

        // The cleanup deletes the tokens that have expired.
        builder.HasIndex(t => t.ExpiresAt);
    }
}
