using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class CustomFieldOptionConfiguration : IEntityTypeConfiguration<CustomFieldOption>
{
    public void Configure(EntityTypeBuilder<CustomFieldOption> builder)
    {
        builder.ToTable("CustomFieldOptions");

        builder.HasKey(cfo => cfo.Id);

        builder.Property(cfo => cfo.Value)
            .IsRequired()
            .HasMaxLength(200);

        builder.Property(cfo => cfo.Label)
            .IsRequired()
            .HasMaxLength(200);

        builder.Property(cfo => cfo.SortOrder)
            .IsRequired()
            .HasDefaultValue(0);

        builder.Property(cfo => cfo.IsActive)
            .IsRequired()
            .HasDefaultValue(true);

        builder.Property(cfo => cfo.CreatedAt)
            .IsRequired();

        builder.HasOne(cfo => cfo.CustomField)
            .WithMany(cf => cf.Options)
            .HasForeignKey(cfo => cfo.CustomFieldId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(cfo => new { cfo.CustomFieldId, cfo.SortOrder });
    }
}
