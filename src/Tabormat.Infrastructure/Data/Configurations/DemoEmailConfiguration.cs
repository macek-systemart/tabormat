using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class DemoEmailConfiguration : IEntityTypeConfiguration<DemoEmail>
{
    public void Configure(EntityTypeBuilder<DemoEmail> builder)
    {
        builder.ToTable("DemoEmails");

        builder.HasKey(e => e.Id);

        builder.Property(e => e.Recipients)
            .IsRequired()
            .HasMaxLength(DemoEmail.RecipientsMaxLength);

        builder.Property(e => e.RecipientsNormalized)
            .IsRequired()
            .HasMaxLength(DemoEmail.RecipientsMaxLength);

        builder.Property(e => e.Subject)
            .IsRequired()
            .HasMaxLength(DemoEmail.SubjectMaxLength);

        builder.Property(e => e.HtmlBody)
            .IsRequired();

        builder.Property(e => e.AttachmentNames)
            .HasMaxLength(DemoEmail.AttachmentNamesMaxLength);

        builder.Property(e => e.CreatedAt)
            .IsRequired();

        // No key to the organizer: the copy is no data of the organizer (a demo erases nobody, and the nightly reset drops the table).
        // The page lists the newest first.
        builder.HasIndex(e => e.CreatedAt)
            .IsDescending();
    }
}
