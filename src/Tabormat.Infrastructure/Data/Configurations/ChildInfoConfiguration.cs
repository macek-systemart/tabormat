using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class ChildInfoConfiguration : IEntityTypeConfiguration<ChildInfo>
{
    public void Configure(EntityTypeBuilder<ChildInfo> builder)
    {
        builder.ToTable("ChildInfos");

        builder.HasKey(c => c.Id);

        builder.Property(c => c.FirstName)
            .IsRequired()
            .HasMaxLength(50);

        builder.Property(c => c.LastName)
            .IsRequired()
            .HasMaxLength(50);

        builder.Property(c => c.DateOfBirth)
            .IsRequired(false);

        builder.Property(c => c.Gender)
            .HasConversion<string>()
            .HasMaxLength(50);

        builder.Property(c => c.Nationality)
            .IsRequired()
            .HasMaxLength(2)
            .HasDefaultValue("CZ");

        builder.Property(c => c.BirthNumber)
            .HasMaxLength(20);

        builder.Property(c => c.HealthInsuranceCompanyOther)
            .HasMaxLength(100);

        builder.Property(c => c.HealthRestrictions)
            .HasMaxLength(1000);

        builder.Property(c => c.CreatedAt)
            .IsRequired();

        builder.Property(c => c.UpdatedAt)
            .IsRequired();

        builder.HasOne(c => c.Application)
            .WithOne()
            .HasForeignKey<ChildInfo>(c => c.ApplicationId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(c => c.ApplicationId)
            .IsUnique();
    }
}
