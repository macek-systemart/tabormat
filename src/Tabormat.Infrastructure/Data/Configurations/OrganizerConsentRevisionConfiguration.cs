using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tabormat.Domain.Entities;

namespace Tabormat.Infrastructure.Data.Configurations;

public sealed class OrganizerConsentRevisionConfiguration : IEntityTypeConfiguration<OrganizerConsentRevision>
{
    public void Configure(EntityTypeBuilder<OrganizerConsentRevision> builder)
    {
        builder.ToTable("OrganizerConsentRevisions");
        builder.HasKey(r => r.Id);
        builder.HasOne<Organizer>().WithMany().HasForeignKey(r => r.OrganizerId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(r => new { r.OrganizerId, r.TemplateId, r.Version }).IsUnique();
        builder.Property(r => r.Name).HasMaxLength(120);
        builder.Property(r => r.Description).HasMaxLength(500);
        builder.Property(r => r.Text).HasMaxLength(10000);
    }
}
