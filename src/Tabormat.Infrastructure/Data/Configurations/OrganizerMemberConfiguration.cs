using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tabormat.Domain.Entities;

namespace Tabormat.Infrastructure.Data.Configurations;

public class OrganizerMemberConfiguration : IEntityTypeConfiguration<OrganizerMember>
{
    public void Configure(EntityTypeBuilder<OrganizerMember> builder)
    {
        builder.HasKey(m => m.UserId);
        builder.HasOne(m => m.User).WithOne().HasForeignKey<OrganizerMember>(m => m.UserId);
        builder.HasOne<Organizer>().WithMany().HasForeignKey(m => m.OrganizerId);
        builder.Property(m => m.Role).HasConversion<string>().HasMaxLength(20);
        builder.Property(m => m.FullName).HasMaxLength(150);
    }
}
