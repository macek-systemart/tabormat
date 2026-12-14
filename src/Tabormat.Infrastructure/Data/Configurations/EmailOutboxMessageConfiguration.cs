using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class EmailOutboxMessageConfiguration : IEntityTypeConfiguration<EmailOutboxMessage>
{
    public void Configure(EntityTypeBuilder<EmailOutboxMessage> builder)
    {
        builder.ToTable("EmailOutboxMessages");

        builder.HasKey(m => m.Id);

        builder.Property(m => m.MessageId)
            .IsRequired();

        builder.Property(m => m.Payload)
            .IsRequired();

        builder.Property(m => m.LastError)
            .HasMaxLength(1000);

        builder.Property(m => m.NextAttemptAt)
            .IsRequired();

        builder.Property(m => m.CreatedAt)
            .IsRequired();

        builder.HasIndex(m => m.NextAttemptAt);

        // The e-mails that wait for the mail to be set up are few and counted per organizer (the banner) and released as a group (the dispatcher).
        builder.HasIndex(m => m.OrganizerId)
            .HasFilter("\"AwaitsMailSetup\"");

        // Restrict: a set is removed only once no message needs it (EmailOutboxDispatcher).
        builder.HasOne(m => m.AttachmentSet)
            .WithMany()
            .HasForeignKey(m => m.AttachmentSetId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
