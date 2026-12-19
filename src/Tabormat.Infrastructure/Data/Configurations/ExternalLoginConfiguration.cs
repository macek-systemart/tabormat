using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tabormat.Domain.Entities;

namespace Tabormat.Infrastructure.Data.Configurations;

public class ExternalLoginConfiguration : IEntityTypeConfiguration<ExternalLogin>
{
    public void Configure(EntityTypeBuilder<ExternalLogin> builder)
    {
        builder.ToTable("ExternalLogins");

        builder.HasKey(l => l.Id);

        builder.Property(l => l.Provider)
            .IsRequired()
            .HasMaxLength(ExternalLogin.ProviderMaxLength);

        builder.Property(l => l.Subject)
            .IsRequired()
            .HasMaxLength(ExternalLogin.SubjectMaxLength);

        builder.Property(l => l.CreatedAt)
            .IsRequired();

        builder.Property(l => l.LastUsedAt)
            .IsRequired();

        // A Google account signs in to one account, and an account has one Google account: two sign-ins of the same new account at once, or two links,
        // cannot both win.
        builder.HasIndex(l => new { l.Provider, l.Subject })
            .IsUnique();

        builder.HasIndex(l => new { l.UserId, l.Provider })
            .IsUnique();

        builder.HasOne(l => l.User)
            .WithMany()
            .HasForeignKey(l => l.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
