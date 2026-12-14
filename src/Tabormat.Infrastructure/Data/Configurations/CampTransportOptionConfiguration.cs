using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tabormat.Domain.Entities;

namespace Tabormat.Infrastructure.Data.Configurations;

/// <summary>The ways to get to an event and home from it (D-145).</summary>
public class CampTransportOptionConfiguration : IEntityTypeConfiguration<CampTransportOption>
{
    public void Configure(EntityTypeBuilder<CampTransportOption> builder)
    {
        builder.ToTable("CampTransportOptions");

        builder.HasKey(o => o.Id);

        builder.Property(o => o.Direction).IsRequired().HasConversion<string>().HasMaxLength(20);

        builder.Property(o => o.Name)
            .IsRequired()
            .HasMaxLength(CampTransportOption.NameMaxLength);

        builder.Property(o => o.Place)
            .HasMaxLength(CampTransportOption.PlaceMaxLength);

        builder.Property(o => o.Time).IsRequired();

        builder.Property(o => o.CreatedAt).IsRequired();

        builder.Property(o => o.UpdatedAt).IsRequired();

        // The options live and die with the event.
        builder.HasOne(o => o.Camp)
            .WithMany()
            .HasForeignKey(o => o.CampId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(o => new { o.CampId, o.Direction, o.Time });
    }
}
