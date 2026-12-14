using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class InboundEmailAttachmentConfiguration : IEntityTypeConfiguration<InboundEmailAttachment>
{
    public void Configure(EntityTypeBuilder<InboundEmailAttachment> builder)
    {
        builder.ToTable("InboundEmailAttachments");

        builder.HasKey(a => a.Id);

        builder.Property(a => a.FileName)
            .IsRequired()
            .HasMaxLength(255);

        builder.Property(a => a.ContentType)
            .IsRequired()
            .HasMaxLength(255);

        builder.Property(a => a.Size)
            .IsRequired();

        builder.Property(a => a.PartIndex)
            .IsRequired();

        builder.Property(a => a.ContentId)
            .IsRequired(false)
            .HasMaxLength(512);

        builder.Property(a => a.IsInline)
            .IsRequired();

        // One row per part of the raw message; also the index of the foreign key.
        builder.HasIndex(a => new { a.InboundEmailId, a.PartIndex })
            .IsUnique();
    }
}
