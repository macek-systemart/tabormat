using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tabormat.Domain.Entities;

namespace Tabormat.Infrastructure.Data.Configurations;

public class ExternalSignInRequestConfiguration : IEntityTypeConfiguration<ExternalSignInRequest>
{
    public void Configure(EntityTypeBuilder<ExternalSignInRequest> builder)
    {
        builder.ToTable("ExternalSignInRequests");

        builder.HasKey(r => r.Id);

        // SHA-256, hexadecimal: the state, the binding and the ticket themselves are never stored.
        builder.Property(r => r.StateHash)
            .IsRequired()
            .HasMaxLength(64);

        builder.HasIndex(r => r.StateHash)
            .IsUnique();

        builder.Property(r => r.BindingHash)
            .IsRequired()
            .HasMaxLength(64);

        builder.Property(r => r.TicketHash)
            .HasMaxLength(64);

        builder.HasIndex(r => r.TicketHash)
            .IsUnique();

        builder.Property(r => r.CodeVerifier)
            .HasMaxLength(128);

        builder.Property(r => r.Nonce)
            .HasMaxLength(128);

        builder.Property(r => r.ReturnUrl)
            .HasMaxLength(ExternalSignInRequest.ReturnUrlMaxLength);

        builder.Property(r => r.ResultSubject)
            .HasMaxLength(ExternalLogin.SubjectMaxLength);

        builder.Property(r => r.ResultError)
            .HasMaxLength(ExternalSignInRequest.ResultErrorMaxLength);

        builder.Property(r => r.CreatedAt)
            .IsRequired();

        builder.Property(r => r.ExpiresAt)
            .IsRequired();

        builder.HasIndex(r => r.ExpiresAt);

        // The erasure of an account deletes its requests itself (the account is anonymized, not deleted); the cascade covers an account that is deleted.
        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(r => r.LinkUserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(r => r.ResultUserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
