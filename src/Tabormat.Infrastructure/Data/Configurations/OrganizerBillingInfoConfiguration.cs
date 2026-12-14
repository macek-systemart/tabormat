using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class OrganizerBillingInfoConfiguration : IEntityTypeConfiguration<OrganizerBillingInfo>
{
    public void Configure(EntityTypeBuilder<OrganizerBillingInfo> builder)
    {
        builder.ToTable("OrganizerBillingInfos");

        builder.HasKey(b => b.Id);

        builder.Property(b => b.BillingName)
            .IsRequired()
            .HasMaxLength(120);

        builder.Property(b => b.ICO)
            .HasMaxLength(20);

        builder.Property(b => b.DIC)
            .HasMaxLength(20);

        builder.Property(b => b.Street)
            .IsRequired()
            .HasMaxLength(120);

        builder.Property(b => b.City)
            .IsRequired()
            .HasMaxLength(60);

        builder.Property(b => b.PostalCode)
            .IsRequired()
            .HasMaxLength(20);

        builder.Property(b => b.Country)
            .IsRequired()
            .HasMaxLength(10)
            .HasDefaultValue("CZ");

        builder.Property(b => b.BankAccount)
            .HasMaxLength(50);

        builder.Property(b => b.BankAccountIBAN)
            .HasMaxLength(34);

        builder.HasOne(b => b.Organizer)
            .WithOne()
            .HasForeignKey<OrganizerBillingInfo>(b => b.OrganizerId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(b => b.OrganizerId)
            .IsUnique();
    }
}
