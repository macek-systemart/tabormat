using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class CustomFieldConfiguration : IEntityTypeConfiguration<CustomField>
{
    public void Configure(EntityTypeBuilder<CustomField> builder)
    {
        builder.ToTable("CustomFields");

        builder.HasKey(cf => cf.Id);

        builder.Property(cf => cf.FieldType)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(50);

        builder.Property(cf => cf.Label)
            .IsRequired()
            .HasMaxLength(100);

        builder.Property(cf => cf.Description)
            .HasMaxLength(500);

        builder.Property(cf => cf.IsRequired)
            .IsRequired()
            .HasDefaultValue(false);

        builder.Property(cf => cf.IsSensitive)
            .IsRequired()
            .HasDefaultValue(false);

        // The parent may change the answer after sending the application, until the deadline (D-143).
        builder.Property(cf => cf.EditableAfterSubmit)
            .IsRequired()
            .HasDefaultValue(false);

        builder.Property(cf => cf.SortOrder)
            .IsRequired()
            .HasDefaultValue(0);

        builder.Property(cf => cf.ValidationMinLength)
            .IsRequired(false);

        builder.Property(cf => cf.ValidationMaxLength)
            .IsRequired(false);

        builder.Property(cf => cf.ValidationRegex)
            .IsRequired(false)
            .HasMaxLength(500);

        builder.Property(cf => cf.ValidationMinValue)
            .IsRequired(false)
            .HasPrecision(18, 2);

        builder.Property(cf => cf.ValidationMaxValue)
            .IsRequired(false)
            .HasPrecision(18, 2);

        builder.Property(cf => cf.ValidationMinDate)
            .IsRequired(false);

        builder.Property(cf => cf.ValidationMaxDate)
            .IsRequired(false);

        builder.Property(cf => cf.ValidationMaxSelectCount)
            .IsRequired(false);

        builder.Property(cf => cf.ValidationAllowedFileTypes)
            .IsRequired(false);

        builder.Property(cf => cf.ValidationMaxFileSizeMB)
            .IsRequired(false);

        builder.Property(cf => cf.CreatedAt)
            .IsRequired();

        builder.Property(cf => cf.UpdatedAt)
            .IsRequired();

        builder.HasOne(cf => cf.Camp)
            .WithMany()
            .HasForeignKey(cf => cf.CampId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(cf => new { cf.CampId, cf.SortOrder });
    }
}
