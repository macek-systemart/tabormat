using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tabormat.Domain.Entities;

namespace Tabormat.Infrastructure.Data.Configurations;

public class PasskeyCredentialConfiguration : IEntityTypeConfiguration<PasskeyCredential>
{
    public void Configure(EntityTypeBuilder<PasskeyCredential> builder)
    {
        builder.ToTable("PasskeyCredentials");

        builder.HasKey(c => c.Id);

        builder.Property(c => c.CredentialId)
            .IsRequired()
            .HasMaxLength(PasskeyCredential.CredentialIdMaxLength);

        // A credential signs in to one account: two registrations of the same authenticator answer cannot both win.
        builder.HasIndex(c => c.CredentialId)
            .IsUnique();

        builder.Property(c => c.PublicKey)
            .IsRequired();

        builder.Property(c => c.Name)
            .IsRequired()
            .HasMaxLength(PasskeyCredential.NameMaxLength);

        builder.Property(c => c.CreatedAt)
            .IsRequired();

        builder.HasIndex(c => c.UserId);

        builder.HasOne(c => c.User)
            .WithMany()
            .HasForeignKey(c => c.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class PasskeyChallengeConfiguration : IEntityTypeConfiguration<PasskeyChallenge>
{
    public void Configure(EntityTypeBuilder<PasskeyChallenge> builder)
    {
        builder.ToTable("PasskeyChallenges");

        builder.HasKey(c => c.Id);

        // SHA-256, hexadecimal: the id the browser holds is never stored.
        builder.Property(c => c.IdHash)
            .IsRequired()
            .HasMaxLength(64);

        builder.HasIndex(c => c.IdHash)
            .IsUnique();

        builder.Property(c => c.OptionsJson)
            .IsRequired();

        builder.Property(c => c.CreatedAt)
            .IsRequired();

        builder.Property(c => c.ExpiresAt)
            .IsRequired();

        builder.HasIndex(c => c.ExpiresAt);

        // The erasure of an account deletes its ceremonies itself (the account is anonymized, not deleted); the cascade covers an account that is deleted.
        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(c => c.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
