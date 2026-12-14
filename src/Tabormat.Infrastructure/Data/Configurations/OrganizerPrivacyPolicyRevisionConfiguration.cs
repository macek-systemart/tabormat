using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class OrganizerPrivacyPolicyRevisionConfiguration : IEntityTypeConfiguration<OrganizerPrivacyPolicyRevision>
{
    public void Configure(EntityTypeBuilder<OrganizerPrivacyPolicyRevision> builder)
    {
        builder.ToTable("OrganizerPrivacyPolicyRevisions");

        builder.HasKey(r => r.Id);

        builder.Property(r => r.Content)
            .IsRequired()
            .HasMaxLength(50000);

        builder.Property(r => r.Version)
            .IsRequired();

        builder.Property(r => r.CreatedAt)
            .IsRequired();

        builder.HasOne(r => r.Organizer)
            .WithMany()
            .HasForeignKey(r => r.OrganizerId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(r => new { r.OrganizerId, r.Version })
            .IsUnique();
    }
}
