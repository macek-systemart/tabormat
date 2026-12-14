using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class InvoiceConfiguration : IEntityTypeConfiguration<Invoice>
{
    public void Configure(EntityTypeBuilder<Invoice> builder)
    {
        builder.ToTable("Invoices");

        builder.HasKey(i => i.Id);

        builder.Property(i => i.InvoiceNumber)
            .IsRequired()
            .HasMaxLength(100);

        // D-054: every organizer has its own series, so a number is unique per organizer (the supplier), not globally.
        builder.HasIndex(i => new { i.OrganizerId, i.InvoiceNumber })
            .IsUnique();

        builder.Property(i => i.Amount)
            .IsRequired()
            .HasPrecision(18, 2);

        builder.Property(i => i.PaidAmount)
            .IsRequired()
            .HasPrecision(18, 2)
            .HasDefaultValue(0m);

        builder.Property(i => i.Currency)
            .IsRequired()
            .HasMaxLength(10)
            .HasDefaultValue("CZK");

        builder.Property(i => i.DueDate)
            .IsRequired();

        builder.Property(i => i.VariableSymbol)
            .IsRequired(false)
            .HasMaxLength(100);

        builder.Property(i => i.Status)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(50)
            .HasDefaultValue(InvoiceStatus.Draft);

        builder.Property(i => i.IsGenerated)
            .IsRequired();

        builder.Property(i => i.FilePath)
            .IsRequired(false)
            .HasMaxLength(500);

        builder.Property(i => i.IssuedAt)
            .IsRequired(false);

        builder.Property(i => i.SentAt)
            .IsRequired(false);

        builder.Property(i => i.PaidAt)
            .IsRequired(false);

        builder.Property(i => i.CancelledAt)
            .IsRequired(false);

        builder.Property(i => i.CancelReason)
            .IsRequired(false)
            .HasMaxLength(500);

        builder.Property(i => i.ReminderCount)
            .IsRequired()
            .HasDefaultValue(0);

        builder.Property(i => i.LastReminderSentAt)
            .IsRequired(false);

        builder.Property(i => i.CreatedAt)
            .IsRequired();

        builder.Property(i => i.UpdatedAt)
            .IsRequired();

        // B-302: the supplier copy, the same lengths as OrganizerBillingInfo (no default: an invoice issued without billing details has none).
        builder.Property(i => i.SupplierName).HasMaxLength(120);
        builder.Property(i => i.SupplierICO).HasMaxLength(20);
        builder.Property(i => i.SupplierDIC).HasMaxLength(20);
        builder.Property(i => i.SupplierStreet).HasMaxLength(120);
        builder.Property(i => i.SupplierCity).HasMaxLength(60);
        builder.Property(i => i.SupplierPostalCode).HasMaxLength(20);
        builder.Property(i => i.SupplierCountry).HasMaxLength(10);
        builder.Property(i => i.SupplierBankAccount).HasMaxLength(50);
        builder.Property(i => i.SupplierBankAccountIBAN).HasMaxLength(34);

        // Npgsql maps a uint row version to the system column xmin (no new column in the table).
        builder.Property(i => i.Version)
            .IsRowVersion();

        builder.HasOne(i => i.Application)
            .WithMany()
            .HasForeignKey(i => i.ApplicationId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(i => i.ApplicationId);

        // Same owner as the application's camp; deleting the organizer deletes its camps and invoices anyway.
        builder.HasOne<Organizer>()
            .WithMany()
            .HasForeignKey(i => i.OrganizerId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
