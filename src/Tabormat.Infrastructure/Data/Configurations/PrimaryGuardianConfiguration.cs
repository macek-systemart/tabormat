using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class PrimaryGuardianConfiguration : IEntityTypeConfiguration<PrimaryGuardian>
{
    public void Configure(EntityTypeBuilder<PrimaryGuardian> builder)
    {
        builder.ToTable("PrimaryGuardians");

        builder.HasKey(p => p.Id);

        builder.Property(p => p.FirstName)
            .IsRequired()
            .HasMaxLength(50);

        builder.Property(p => p.LastName)
            .IsRequired()
            .HasMaxLength(50);

        builder.Property(p => p.Relationship)
            .IsRequired(false)
            .HasConversion<string>()
            .HasMaxLength(50);

        builder.Property(p => p.Email)
            .IsRequired()
            .HasMaxLength(256);

        builder.Property(p => p.Phone)
            .IsRequired()
            .HasMaxLength(50);

        builder.Property(p => p.Address)
            .HasMaxLength(200);

        builder.Property(p => p.CreatedAt)
            .IsRequired();

        builder.Property(p => p.UpdatedAt)
            .IsRequired();

        builder.HasOne(p => p.Application)
            .WithOne()
            .HasForeignKey<PrimaryGuardian>(p => p.ApplicationId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(p => p.ApplicationId)
            .IsUnique();
    }
}
