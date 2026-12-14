using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class InvoiceNumberCounterConfiguration : IEntityTypeConfiguration<InvoiceNumberCounter>
{
    public void Configure(EntityTypeBuilder<InvoiceNumberCounter> builder)
    {
        builder.ToTable("InvoiceNumberCounters");

        builder.HasKey(c => c.SeriesKey);

        builder.Property(c => c.SeriesKey)
            .HasMaxLength(150);

        builder.Property(c => c.LastValue)
            .IsRequired();
    }
}
