using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class McpGrantConfiguration : IEntityTypeConfiguration<McpGrant>
{
    public void Configure(EntityTypeBuilder<McpGrant> builder)
    {
        builder.ToTable("McpGrants");

        builder.HasKey(g => g.Id);

        builder.Property(g => g.ClientId)
            .IsRequired()
            .HasMaxLength(OAuthClient.ClientIdMaxLength);

        // The snapshot of the client at the consent (B-370).
        builder.Property(g => g.ClientName)
            .IsRequired()
            .HasMaxLength(OAuthClient.NameMaxLength);

        builder.Property(g => g.ClientSource)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(20);

        builder.Property(g => g.ClientIdHost)
            .HasMaxLength(McpGrant.HostMaxLength);

        builder.Property(g => g.VerifiedVendor)
            .IsRequired();

        builder.Property(g => g.ReturnHost)
            .IsRequired()
            .HasMaxLength(McpGrant.HostMaxLength);

        builder.Property(g => g.Scopes)
            .IsRequired()
            .HasMaxLength(OAuthAuthorizationRequest.ScopesMaxLength);

        builder.Property(g => g.Role)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(20);

        builder.Property(g => g.SecurityStamp)
            .IsRequired();

        builder.Property(g => g.CreatedAt)
            .IsRequired();

        builder.Property(g => g.RevokedReason)
            .HasMaxLength(McpGrant.RevokedReasonMaxLength);

        // A deleted user takes the grants along; a client with a grant cannot be deleted (the cleanup only removes clients without grants).
        builder.HasOne(g => g.User)
            .WithMany()
            .HasForeignKey(g => g.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(g => g.Client)
            .WithMany()
            .HasForeignKey(g => g.ClientId)
            .OnDelete(DeleteBehavior.Restrict);

        // "My connected applications" and the replacement of an older grant of the same user and client.
        builder.HasIndex(g => new { g.UserId, g.ClientId });

        builder.HasIndex(g => g.ClientId);
    }
}
