using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class InboundMessageConfiguration : IEntityTypeConfiguration<InboundMessage>
{
    public void Configure(EntityTypeBuilder<InboundMessage> builder)
    {
        builder.ToTable("InboundMessages");

        builder.HasKey(m => m.Id);

        builder.Property(m => m.Source)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(20);

        builder.Property(m => m.Size)
            .IsRequired();

        builder.Property(m => m.RawPath)
            .IsRequired()
            .HasMaxLength(500);

        builder.Property(m => m.ReceivedAt)
            .IsRequired();

        builder.Property(m => m.Status)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(20);

        builder.Property(m => m.Attempts)
            .IsRequired();

        builder.Property(m => m.LastAttemptAt)
            .IsRequired(false);

        builder.Property(m => m.LastError)
            .IsRequired(false)
            .HasMaxLength(200);

        builder.Property(m => m.ProcessedAt)
            .IsRequired(false);

        // The mailbox belongs to the organizer. The application never deletes an organizer, so the cascade only serves a
        // database that is cleaned up by hand.
        builder.HasOne(m => m.Organizer)
            .WithMany()
            .HasForeignKey(m => m.OrganizerId)
            .OnDelete(DeleteBehavior.Cascade);

        // The processor picks the oldest messages of a status.
        builder.HasIndex(m => new { m.Status, m.ReceivedAt });
    }
}
