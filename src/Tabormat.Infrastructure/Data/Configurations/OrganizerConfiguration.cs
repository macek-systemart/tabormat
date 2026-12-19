using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class OrganizerConfiguration : IEntityTypeConfiguration<Organizer>
{
    public void Configure(EntityTypeBuilder<Organizer> builder)
    {
        builder.ToTable("Organizers");

        builder.HasKey(o => o.Id);

        builder.Property(o => o.OrganizationName)
            .IsRequired()
            .HasMaxLength(120);

        builder.Property(o => o.ShortName)
            .HasMaxLength(60);

        builder.Property(o => o.Website)
            .HasMaxLength(500);

        builder.Property(o => o.ContactEmail)
            .IsRequired()
            .HasMaxLength(256);

        builder.Property(o => o.ContactPhone)
            .HasMaxLength(50);

        builder.Property(o => o.BrandColor)
            .HasMaxLength(7);

        builder.Property(o => o.LogoPath)
            .HasMaxLength(500);

        builder.Property(o => o.IsVatPayer)
            .IsRequired()
            .HasDefaultValue(false);

        builder.Property(o => o.InvoiceNumberTemplate)
            .IsRequired()
            .HasMaxLength(Tabormat.Shared.InvoiceNumberTemplate.MaxLength)
            .HasDefaultValue(Tabormat.Shared.InvoiceNumberTemplate.Default);

        builder.Property(o => o.SingleEventMode)
            .IsRequired()
            .HasDefaultValue(false);

        builder.Property(o => o.NoEventText)
            .HasMaxLength(Tabormat.Shared.SingleEventHome.NoEventTextMaxLength);

        builder.Property(o => o.CreatedAt)
            .IsRequired();

        builder.Property(o => o.UpdatedAt)
            .IsRequired();

        builder.HasOne(o => o.User)
            .WithOne()
            .HasForeignKey<Organizer>(o => o.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(o => o.UserId)
            .IsUnique();
    }
}
