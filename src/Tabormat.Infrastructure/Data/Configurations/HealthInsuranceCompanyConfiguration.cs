using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class HealthInsuranceCompanyConfiguration : IEntityTypeConfiguration<HealthInsuranceCompany>
{
    public void Configure(EntityTypeBuilder<HealthInsuranceCompany> builder)
    {
        builder.ToTable("HealthInsuranceCompanies");

        builder.HasKey(h => h.Id);

        builder.Property(h => h.Code)
            .IsRequired()
            .HasMaxLength(20);

        builder.HasIndex(h => h.Code)
            .IsUnique();

        builder.Property(h => h.Name)
            .IsRequired()
            .HasMaxLength(100);

        builder.Property(h => h.IsActive)
            .IsRequired()
            .HasDefaultValue(true);

        SeedData(builder);
    }

    private static void SeedData(EntityTypeBuilder<HealthInsuranceCompany> builder)
    {
        builder.HasData(
            new HealthInsuranceCompany
            {
                Id = new Guid("b0000000-0000-0000-0000-000000000001"),
                Code = "111",
                Name = "VZP",
                IsActive = true
            },
            new HealthInsuranceCompany
            {
                Id = new Guid("b0000000-0000-0000-0000-000000000002"),
                Code = "201",
                Name = "VOZP",
                IsActive = true
            },
            new HealthInsuranceCompany
            {
                Id = new Guid("b0000000-0000-0000-0000-000000000003"),
                Code = "205",
                Name = "ČPZP",
                IsActive = true
            },
            new HealthInsuranceCompany
            {
                Id = new Guid("b0000000-0000-0000-0000-000000000004"),
                Code = "207",
                Name = "OZP",
                IsActive = true
            },
            new HealthInsuranceCompany
            {
                Id = new Guid("b0000000-0000-0000-0000-000000000005"),
                Code = "209",
                Name = "ZPŠ",
                IsActive = true
            },
            new HealthInsuranceCompany
            {
                Id = new Guid("b0000000-0000-0000-0000-000000000006"),
                Code = "211",
                Name = "ZPMV",
                IsActive = true
            },
            new HealthInsuranceCompany
            {
                Id = new Guid("b0000000-0000-0000-0000-000000000007"),
                Code = "213",
                Name = "RBP",
                IsActive = true
            }
        );
    }
}
