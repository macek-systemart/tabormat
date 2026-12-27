using System.Text.Json;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class ApplicationConsentsConfiguration : IEntityTypeConfiguration<ApplicationConsents>
{
    public void Configure(EntityTypeBuilder<ApplicationConsents> builder)
    {
        builder.ToTable("ApplicationConsents");

        builder.HasKey(c => c.Id);

        builder.Property(c => c.Evidence).HasColumnType("jsonb").HasConversion(
            evidence => JsonSerializer.Serialize(evidence, JsonSerializerOptions.Default),
            json => JsonSerializer.Deserialize<ConsentEvidence>(json, JsonSerializerOptions.Default));

        builder.Property(c => c.DataProcessingConsent)
            .IsRequired();

        builder.Property(c => c.CampTermsConsent)
            .IsRequired();

        builder.Property(c => c.ParentNote)
            .HasMaxLength(1000);

        builder.Property(c => c.DataProcessingConsentAt);

        builder.Property(c => c.DataProcessingConsentVersion)
            .IsRequired()
            .HasDefaultValue(0);

        builder.Property(c => c.DataProcessingConsentText)
            .HasMaxLength(OrganizerConsentTextsLimits.MaxLength);

        builder.Property(c => c.CampTermsConsentAt);

        builder.Property(c => c.CampTermsSnapshot)
            .HasMaxLength(10000);

        builder.Property(c => c.OrganizerPrivacyPolicyConsent)
            .IsRequired();

        builder.Property(c => c.OrganizerPrivacyPolicyConsentAt);

        builder.Property(c => c.OrganizerPrivacyPolicyVersion)
            .IsRequired()
            .HasDefaultValue(0);

        builder.Property(c => c.OrganizerPrivacyPolicyConsentTextVersion)
            .IsRequired()
            .HasDefaultValue(0);

        builder.Property(c => c.OrganizerPrivacyPolicyConsentText)
            .HasMaxLength(OrganizerConsentTextsLimits.MaxLength);

        builder.Property(c => c.CreatedAt)
            .IsRequired();

        builder.Property(c => c.UpdatedAt)
            .IsRequired();

        builder.HasOne(c => c.Application)
            .WithOne()
            .HasForeignKey<ApplicationConsents>(c => c.ApplicationId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(c => c.ApplicationId)
            .IsUnique();
    }
}
