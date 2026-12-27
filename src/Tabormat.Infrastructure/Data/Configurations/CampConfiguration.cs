using Tabormat.Domain.Entities;
using System.Text.Json;
using Tabormat.Shared.DTOs;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class CampConfiguration : IEntityTypeConfiguration<Camp>
{
    public void Configure(EntityTypeBuilder<Camp> builder)
    {
        builder.ToTable("Camps");

        builder.HasKey(c => c.Id);

        builder.Property(c => c.Name)
            .IsRequired()
            .HasMaxLength(120);

        builder.Property(c => c.EventType)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(20)
            .HasDefaultValue(Tabormat.Shared.Enums.EventType.Camp);

        builder.Property(c => c.StartDate)
            .IsRequired();

        builder.Property(c => c.EndDate)
            .IsRequired();

        builder.Property(c => c.Capacity)
            .IsRequired();

        builder.Property(c => c.Price)
            .IsRequired()
            .HasPrecision(18, 2);

        builder.Property(c => c.Currency)
            .IsRequired()
            .HasMaxLength(10)
            .HasDefaultValue("CZK");

        builder.Property(c => c.Description)
            .HasMaxLength(2000);

        builder.Property(c => c.WebsiteUrl)
            .HasMaxLength(500);

        builder.Property(c => c.Location)
            .HasMaxLength(120);

        builder.Property(c => c.RequireBirthNumber)
            .IsRequired()
            .HasDefaultValue(true);

        // Text to text as JSON; the converter keeps the provider from mapping the dictionary to hstore, and the comparer sees a change inside it.
        builder.Property(c => c.FieldSettings)
            .IsRequired(false)
            .HasColumnType("jsonb")
            .HasConversion(
                settings => JsonSerializer.Serialize(settings, JsonSerializerOptions.Default),
                json => JsonSerializer.Deserialize<Dictionary<string, string>>(json, JsonSerializerOptions.Default),
                new ValueComparer<Dictionary<string, string>?>(
                    (a, b) => a == b || (a != null && b != null && a.Count == b.Count && !a.Except(b).Any()),
                    settings => settings == null ? 0 : settings.Aggregate(0, (hash, entry) => hash ^ HashCode.Combine(entry.Key, entry.Value)),
                    settings => settings == null ? null : new Dictionary<string, string>(settings)));

        builder.Property(c => c.ConsentSettings).HasColumnType("jsonb").HasConversion(
            settings => JsonSerializer.Serialize(settings, JsonSerializerOptions.Default),
            json => JsonSerializer.Deserialize<CampConsentSettings>(json, JsonSerializerOptions.Default));
        builder.Property(c => c.TermsVersion).HasDefaultValue(1);

        builder.Property(c => c.TermsEnabled)
            .IsRequired()
            .HasDefaultValue(false);

        builder.Property(c => c.TermsText)
            .HasMaxLength(10000);

        builder.Property(c => c.SendDocumentReceivedEmail)
            .IsRequired()
            .HasDefaultValue(true);

        builder.Property(c => c.ParentInfoHtml)
            .HasMaxLength(Camp.ParentInfoMaxLength);

        // The last day on which a parent changes a sent application himself (D-143); null is the default, three days before the start.
        builder.Property(c => c.ParentEditDeadline)
            .IsRequired(false);

        builder.Property(c => c.IsRegistrationOpen)
            .IsRequired()
            .HasDefaultValue(false);

        builder.Property(c => c.ShowCapacity)
            .IsRequired()
            .HasDefaultValue(false);

        // The waitlist (D-128, D-129): on by default for the events that exist already too (the migration fills in the defaults).
        builder.Property(c => c.AllowWaitlist)
            .IsRequired()
            .HasDefaultValue(true);

        builder.Property(c => c.WaitlistOfferDays)
            .IsRequired()
            .HasDefaultValue(Tabormat.Shared.WaitlistRules.DefaultOfferDays);

        builder.Property(c => c.CustomPosterPath).HasMaxLength(500);

        builder.Property(c => c.PhotoPath)
            .HasMaxLength(500);

        builder.Property(c => c.CreatedAt)
            .IsRequired();

        builder.Property(c => c.UpdatedAt)
            .IsRequired();

        builder.Property(c => c.InvoiceSeriesEnabled)
            .IsRequired()
            .HasDefaultValue(false);

        builder.Property(c => c.InvoiceNumberTemplate)
            .HasMaxLength(Tabormat.Shared.InvoiceNumberTemplate.MaxLength);

        builder.Property(c => c.InvoiceEventCode)
            .HasMaxLength(Tabormat.Shared.InvoiceNumberTemplate.MaxEventCodeLength);

        builder.Property(c => c.DeletedAt)
            .IsRequired(false);

        builder.HasOne(c => c.Organizer)
            .WithMany()
            .HasForeignKey(c => c.OrganizerId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(c => c.OrganizerId);
    }
}
