using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class OrganizerConsentTextsConfiguration : IEntityTypeConfiguration<OrganizerConsentTexts>
{
    public void Configure(EntityTypeBuilder<OrganizerConsentTexts> builder)
    {
        builder.ToTable("OrganizerConsentTexts");

        builder.HasKey(t => t.Id);

        builder.Property(t => t.DataProcessingText).IsRequired().HasMaxLength(OrganizerConsentTextsLimits.MaxLength);
        builder.Property(t => t.PrivacyPolicyConsentText).IsRequired().HasMaxLength(OrganizerConsentTextsLimits.MaxLength);
        builder.Property(t => t.SelfDepartureText).IsRequired().HasMaxLength(OrganizerConsentTextsLimits.MaxLength);

        builder.Property(t => t.CreatedAt).IsRequired();
        builder.Property(t => t.UpdatedAt).IsRequired();

        builder.HasOne(t => t.Organizer)
            .WithOne(o => o.ConsentTexts)
            .HasForeignKey<OrganizerConsentTexts>(t => t.OrganizerId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(t => t.OrganizerId).IsUnique();
    }
}
