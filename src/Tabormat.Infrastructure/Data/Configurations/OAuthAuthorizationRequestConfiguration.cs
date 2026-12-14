using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class OAuthAuthorizationRequestConfiguration : IEntityTypeConfiguration<OAuthAuthorizationRequest>
{
    public void Configure(EntityTypeBuilder<OAuthAuthorizationRequest> builder)
    {
        builder.ToTable("OAuthAuthorizationRequests");

        builder.HasKey(r => r.Id);

        // SHA-256, hexadecimal; the request id itself is never stored.
        builder.Property(r => r.IdHash)
            .IsRequired()
            .HasMaxLength(64);

        builder.HasIndex(r => r.IdHash)
            .IsUnique();

        builder.Property(r => r.ClientId)
            .IsRequired()
            .HasMaxLength(OAuthClient.ClientIdMaxLength);

        builder.Property(r => r.RedirectUri)
            .IsRequired()
            .HasMaxLength(OAuthAuthorizationRequest.RedirectUriMaxLength);

        builder.Property(r => r.State)
            .HasMaxLength(OAuthAuthorizationRequest.StateMaxLength);

        // The S256 challenge is 43 characters of base64url.
        builder.Property(r => r.CodeChallenge)
            .IsRequired()
            .HasMaxLength(128);

        builder.Property(r => r.Scopes)
            .IsRequired()
            .HasMaxLength(OAuthAuthorizationRequest.ScopesMaxLength);

        builder.Property(r => r.CreatedAt)
            .IsRequired();

        builder.Property(r => r.ExpiresAt)
            .IsRequired();

        builder.HasOne(r => r.Client)
            .WithMany()
            .HasForeignKey(r => r.ClientId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(r => r.ClientId);

        // The user who opened the request (B-371): a deleted user takes the open requests along, which are ten minutes old at most.
        builder.HasOne(r => r.User)
            .WithMany()
            .HasForeignKey(r => r.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(r => r.UserId);

        // The cleanup deletes the requests that have expired.
        builder.HasIndex(r => r.ExpiresAt);
    }
}
