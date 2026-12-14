using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

/// <summary>The answers the organizer sent from the mailbox and the names of what they carried (B-282, D-103).</summary>
public class InboundEmailReplyConfiguration : IEntityTypeConfiguration<InboundEmailReply>
{
    public const int RecipientMaxLength = 320;

    public const int FileNameMaxLength = 255;

    public void Configure(EntityTypeBuilder<InboundEmailReply> builder)
    {
        builder.ToTable("InboundEmailReplies");

        builder.HasKey(r => r.Id);

        builder.Property(r => r.SentAt)
            .IsRequired();

        builder.Property(r => r.Recipient)
            .IsRequired()
            .HasMaxLength(RecipientMaxLength);

        builder.Property(r => r.Subject)
            .IsRequired();

        builder.Property(r => r.Body)
            .IsRequired();

        builder.Property(r => r.SentByUserId)
            .IsRequired(false);

        builder.Property(r => r.EmailMessageId)
            .IsRequired();

        builder.Property(r => r.DeliveryStatus)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(20);

        // The answer lives and dies with the e-mail it answers: the delete of the e-mail (the queue row, cascading to the e-mail) and the erasure
        // of the organizer (a delete of the queue rows) leave nothing of it behind.
        builder.HasOne(r => r.InboundEmail)
            .WithMany(e => e.Replies)
            .HasForeignKey(r => r.InboundEmailId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(r => r.SentByUser)
            .WithMany()
            .HasForeignKey(r => r.SentByUserId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasMany(r => r.Attachments)
            .WithOne(a => a.Reply)
            .HasForeignKey(a => a.InboundEmailReplyId)
            .OnDelete(DeleteBehavior.Cascade);

        // The answers of one e-mail in the order they were sent; also the index of the foreign key.
        builder.HasIndex(r => new { r.InboundEmailId, r.SentAt });

        // The delivery report names the message by this identifier.
        builder.HasIndex(r => r.EmailMessageId);

        builder.HasIndex(r => r.SentByUserId);
    }
}

public class InboundEmailReplyAttachmentConfiguration : IEntityTypeConfiguration<InboundEmailReplyAttachment>
{
    public void Configure(EntityTypeBuilder<InboundEmailReplyAttachment> builder)
    {
        builder.ToTable("InboundEmailReplyAttachments");

        builder.HasKey(a => a.Id);

        builder.Property(a => a.FileName)
            .IsRequired()
            .HasMaxLength(InboundEmailReplyConfiguration.FileNameMaxLength);

        builder.Property(a => a.Size)
            .IsRequired();

        builder.HasIndex(a => a.InboundEmailReplyId);
    }
}
