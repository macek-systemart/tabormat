using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class InboundEmailConfiguration : IEntityTypeConfiguration<InboundEmail>
{
    /// <summary>The longest <c>Message-ID</c> that is kept; a longer one counts as missing (the e-mail is told apart by its hash). Keeps the unique index far below the row size limit of a btree.</summary>
    public const int MessageIdMaxLength = 512;

    public const int FromAddressMaxLength = 320;

    public const int PreviewMaxLength = 200;

    /// <summary>Unique index of the <c>Message-ID</c> within the organizer's mailbox (deduplication of a message delivered twice).</summary>
    public const string MessageIdIndexName = "IX_InboundEmails_OrganizerId_MessageIdHeader";

    /// <summary>Unique index of the hash of the raw message within the mailbox, for the e-mails without a <c>Message-ID</c>.</summary>
    public const string RawHashIndexName = "IX_InboundEmails_OrganizerId_RawSha256";

    /// <summary>Partial index of the unread, not archived e-mails of a mailbox (E3).</summary>
    public const string UnreadIndexName = "IX_InboundEmails_OrganizerId_Unread";

    public void Configure(EntityTypeBuilder<InboundEmail> builder)
    {
        builder.ToTable("InboundEmails");

        builder.HasKey(e => e.Id);

        builder.Property(e => e.AssignmentSource)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(20);

        builder.Property(e => e.Source)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(20);

        builder.Property(e => e.MessageIdHeader)
            .IsRequired(false)
            .HasMaxLength(MessageIdMaxLength);

        builder.Property(e => e.InReplyTo)
            .IsRequired(false);

        builder.Property(e => e.References)
            .IsRequired();

        builder.Property(e => e.FromAddress)
            .IsRequired()
            .HasMaxLength(FromAddressMaxLength);

        builder.Property(e => e.FromName)
            .IsRequired();

        builder.Property(e => e.To)
            .IsRequired();

        builder.Property(e => e.Cc)
            .IsRequired();

        builder.Property(e => e.ReplyTo)
            .IsRequired(false);

        builder.Property(e => e.Subject)
            .IsRequired();

        // The start of the text for the list (B-280); the longest the preview function produces is its limit plus an ellipsis.
        builder.Property(e => e.Preview)
            .IsRequired()
            .HasMaxLength(PreviewMaxLength);

        builder.Property(e => e.TextBody)
            .IsRequired();

        builder.Property(e => e.HtmlBody)
            .IsRequired();

        builder.Property(e => e.RawPath)
            .IsRequired()
            .HasMaxLength(500);

        builder.Property(e => e.RawSha256)
            .IsRequired()
            .HasMaxLength(64);

        builder.Property(e => e.SenderVerification)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(20);

        // The single checks (SPF, DKIM, DMARC) as JSON; E2d defines its shape, so the summary above is a column of its own.
        builder.Property(e => e.SenderVerificationDetail)
            .IsRequired(false)
            .HasColumnType("jsonb");

        // A message is turned into at most one e-mail; deleting the queue row deletes its e-mail.
        builder.HasOne(e => e.InboundMessage)
            .WithOne(m => m.Email)
            .HasForeignKey<InboundEmail>(e => e.InboundMessageId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(e => e.Organizer)
            .WithMany()
            .HasForeignKey(e => e.OrganizerId)
            .OnDelete(DeleteBehavior.Cascade);

        // A deleted camp or application leaves the e-mail in the mailbox, unassigned.
        builder.HasOne(e => e.Camp)
            .WithMany()
            .HasForeignKey(e => e.CampId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(e => e.Application)
            .WithMany()
            .HasForeignKey(e => e.ApplicationId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasMany(e => e.Attachments)
            .WithOne(a => a.InboundEmail)
            .HasForeignKey(a => a.InboundEmailId)
            .OnDelete(DeleteBehavior.Cascade);

        // The list of the mailbox, newest first.
        builder.HasIndex(e => new { e.OrganizerId, e.ReceivedAt })
            .IsDescending(false, true);

        // The badge of unread e-mails (polled by the menu) and the unread filter: only the rows that still count.
        builder.HasIndex(e => e.OrganizerId)
            .HasFilter("\"ReadAt\" IS NULL AND \"ArchivedAt\" IS NULL")
            .HasDatabaseName(UnreadIndexName);

        // The messages of one thread and the list of the mailbox by threads.
        builder.HasIndex(e => new { e.OrganizerId, e.ThreadKey });

        builder.HasIndex(e => new { e.OrganizerId, e.ApplicationId });

        builder.HasIndex(e => new { e.OrganizerId, e.CampId });

        builder.HasIndex(e => new { e.OrganizerId, e.MessageIdHeader })
            .IsUnique()
            .HasFilter("\"MessageIdHeader\" IS NOT NULL")
            .HasDatabaseName(MessageIdIndexName);

        builder.HasIndex(e => new { e.OrganizerId, e.RawSha256 })
            .IsUnique()
            .HasFilter("\"MessageIdHeader\" IS NULL")
            .HasDatabaseName(RawHashIndexName);
    }
}
