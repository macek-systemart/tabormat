using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class OrganizerMailboxSeenUidConfiguration : IEntityTypeConfiguration<OrganizerMailboxSeenUid>
{
    public void Configure(EntityTypeBuilder<OrganizerMailboxSeenUid> builder)
    {
        builder.ToTable("OrganizerMailboxSeenUids");

        // (MailboxId, Uidl) is the identity: a UIDL is seen once, the key is also the unique index.
        builder.HasKey(u => new { u.MailboxId, u.Uidl });

        builder.Property(u => u.Uidl).IsRequired().HasMaxLength(OrganizerMailboxSeenUid.UidlMaxLength);
        builder.Property(u => u.SeenAt).IsRequired();
        builder.Property(u => u.MissingSince).IsRequired(false);

        builder.HasOne(u => u.Mailbox)
            .WithMany(m => m.SeenUids)
            .HasForeignKey(u => u.MailboxId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
