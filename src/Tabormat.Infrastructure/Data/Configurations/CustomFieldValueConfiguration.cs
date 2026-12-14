using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Infrastructure.Data.Configurations;

public class CustomFieldValueConfiguration : IEntityTypeConfiguration<CustomFieldValue>
{
    public void Configure(EntityTypeBuilder<CustomFieldValue> builder)
    {
        builder.ToTable("CustomFieldValues");

        builder.HasKey(cfv => cfv.Id);

        builder.Property(cfv => cfv.StringValue)
            .IsRequired(false);

        builder.Property(cfv => cfv.NumberValue)
            .IsRequired(false)
            .HasPrecision(18, 2);

        builder.Property(cfv => cfv.DateValue)
            .IsRequired(false);

        builder.Property(cfv => cfv.BoolValue)
            .IsRequired(false);

        builder.Property(cfv => cfv.FileValue)
            .IsRequired(false)
            .HasMaxLength(500);

        builder.Property(cfv => cfv.MultiSelectValues)
            .IsRequired(false)
            .HasColumnType("jsonb");

        builder.Property(cfv => cfv.CreatedAt)
            .IsRequired();

        builder.Property(cfv => cfv.UpdatedAt)
            .IsRequired();

        builder.HasOne(cfv => cfv.Application)
            .WithMany()
            .HasForeignKey(cfv => cfv.ApplicationId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(cfv => cfv.CustomField)
            .WithMany()
            .HasForeignKey(cfv => cfv.CustomFieldId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(cfv => new { cfv.ApplicationId, cfv.CustomFieldId })
            .IsUnique();
    }
}
