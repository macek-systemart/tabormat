using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

/// <summary>The reply an AI assistant drafted to a message of the mailbox, until the organizer sends or discards it (D-108, D-120).</summary>
public class InboxReplyDraftConfiguration : IEntityTypeConfiguration<InboxReplyDraft>
{
    public void Configure(EntityTypeBuilder<InboxReplyDraft> builder)
    {
        builder.ToTable("InboxReplyDrafts");

        builder.HasKey(d => d.Id);

        builder.Property(d => d.ClientName)
            .IsRequired()
            .HasMaxLength(OAuthClient.NameMaxLength);

        builder.Property(d => d.Body)
            .IsRequired()
            .HasMaxLength(InboxReplyDraft.BodyMaxLength);

        builder.Property(d => d.CreatedAt)
            .IsRequired();

        builder.Property(d => d.UpdatedAt)
            .IsRequired();

        // The draft lives and dies with the e-mail it answers (the delete of the e-mail leaves nothing of it), and a message has one.
        builder.HasOne(d => d.InboundEmail)
            .WithOne(e => e.ReplyDraft)
            .HasForeignKey<InboxReplyDraft>(d => d.InboundEmailId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(d => d.InboundEmailId)
            .IsUnique();

        // A deleted user takes the drafts along.
        builder.HasOne(d => d.CreatedByUser)
            .WithMany()
            .HasForeignKey(d => d.CreatedByUserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
