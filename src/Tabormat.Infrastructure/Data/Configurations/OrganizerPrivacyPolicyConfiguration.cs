using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class OrganizerPrivacyPolicyConfiguration : IEntityTypeConfiguration<OrganizerPrivacyPolicy>
{
    public void Configure(EntityTypeBuilder<OrganizerPrivacyPolicy> builder)
    {
        builder.ToTable("OrganizerPrivacyPolicies");

        builder.HasKey(p => p.Id);

        builder.Property(p => p.Content)
            .IsRequired()
            .HasMaxLength(50000);

        builder.Property(p => p.Version)
            .IsRequired()
            .HasDefaultValue(1);

        builder.Property(p => p.CreatedAt)
            .IsRequired();

        builder.Property(p => p.UpdatedAt)
            .IsRequired();

        builder.HasOne(p => p.Organizer)
            .WithOne(o => o.PrivacyPolicy)
            .HasForeignKey<OrganizerPrivacyPolicy>(p => p.OrganizerId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(p => p.OrganizerId)
            .IsUnique();
    }
}
