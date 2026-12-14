using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class EmailOutboxAttachmentSetConfiguration : IEntityTypeConfiguration<EmailOutboxAttachmentSet>
{
    public void Configure(EntityTypeBuilder<EmailOutboxAttachmentSet> builder)
    {
        builder.ToTable("EmailOutboxAttachmentSets");

        builder.HasKey(s => s.Id);

        builder.Property(s => s.Payload)
            .IsRequired();

        builder.Property(s => s.CreatedAt)
            .IsRequired();

        builder.HasIndex(s => s.CreatedAt);
    }
}
