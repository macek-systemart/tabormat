using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class OrganizerMailboxConfiguration : IEntityTypeConfiguration<OrganizerMailbox>
{
    public const int FolderMaxLength = 200;

    public void Configure(EntityTypeBuilder<OrganizerMailbox> builder)
    {
        builder.ToTable("OrganizerMailboxes");

        builder.HasKey(m => m.Id);

        // No database defaults: a new table, the defaults are the initializers of the entity.
        builder.Property(m => m.Protocol).IsRequired().HasConversion<string>().HasMaxLength(10);
        builder.Property(m => m.Host).IsRequired().HasMaxLength(253);
        builder.Property(m => m.Port).IsRequired();
        builder.Property(m => m.Security).IsRequired().HasConversion<string>().HasMaxLength(20);
        builder.Property(m => m.Username).IsRequired().HasMaxLength(256);
        builder.Property(m => m.PasswordCipher).IsRequired(false).HasMaxLength(1024);
        builder.Property(m => m.Folder).IsRequired().HasMaxLength(FolderMaxLength);
        builder.Property(m => m.Enabled).IsRequired();
        builder.Property(m => m.EnabledAt).IsRequired(false);
        builder.Property(m => m.VerifiedAt).IsRequired(false);
        builder.Property(m => m.BaselineAt).IsRequired(false);
        builder.Property(m => m.UidValidity).IsRequired(false);
        builder.Property(m => m.LastUid).IsRequired(false);
        builder.Property(m => m.UidValidityResetAt).IsRequired(false);
        builder.Property(m => m.LastPolledAt).IsRequired(false);
        builder.Property(m => m.LastSuccessAt).IsRequired(false);
        builder.Property(m => m.LastErrorCategory).IsRequired(false).HasMaxLength(50);
        builder.Property(m => m.ConsecutiveFailures).IsRequired();
        builder.Property(m => m.DisabledReason).IsRequired(false).HasMaxLength(50);
        builder.Property(m => m.NextPollAt).IsRequired(false);
        builder.Property(m => m.LeaseUntil).IsRequired(false);
        builder.Property(m => m.SkippedTooLargeCount).IsRequired();
        builder.Property(m => m.CreatedAt).IsRequired();
        builder.Property(m => m.UpdatedAt).IsRequired();

        // Npgsql maps a uint row version to the system column xmin (no new column in the table).
        builder.Property(m => m.Version).IsRowVersion();

        builder.HasOne(m => m.Organizer)
            .WithOne()
            .HasForeignKey<OrganizerMailbox>(m => m.OrganizerId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(m => m.OrganizerId).IsUnique();

        // The poller looks for the mailboxes that are due.
        builder.HasIndex(m => m.NextPollAt);
    }
}
