using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class SecondaryGuardianConfiguration : IEntityTypeConfiguration<SecondaryGuardian>
{
    public void Configure(EntityTypeBuilder<SecondaryGuardian> builder)
    {
        builder.ToTable("SecondaryGuardians");

        builder.HasKey(s => s.Id);

        builder.Property(s => s.FirstName)
            .HasMaxLength(50);

        builder.Property(s => s.LastName)
            .HasMaxLength(50);

        builder.Property(s => s.Relationship)
            .HasConversion<string>()
            .HasMaxLength(50);

        builder.Property(s => s.Email)
            .HasMaxLength(256);

        builder.Property(s => s.Phone)
            .HasMaxLength(50);

        builder.Property(s => s.Address)
            .HasMaxLength(200);

        builder.Property(s => s.CreatedAt)
            .IsRequired();

        builder.Property(s => s.UpdatedAt)
            .IsRequired();

        builder.HasOne(s => s.Application)
            .WithOne()
            .HasForeignKey<SecondaryGuardian>(s => s.ApplicationId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(s => s.ApplicationId)
            .IsUnique();
    }
}
