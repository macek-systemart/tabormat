using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class OrganizerMailSettingsConfiguration : IEntityTypeConfiguration<OrganizerMailSettings>
{
    public void Configure(EntityTypeBuilder<OrganizerMailSettings> builder)
    {
        builder.ToTable("OrganizerMailSettings");

        builder.HasKey(s => s.Id);

        // No database defaults: the defaults are the initializers of the entity (a new table, nothing exists before it).
        builder.Property(s => s.Host).IsRequired(false).HasMaxLength(253);
        builder.Property(s => s.Port).IsRequired(false);
        builder.Property(s => s.Security).IsRequired().HasConversion<string>().HasMaxLength(20);
        builder.Property(s => s.Username).IsRequired(false).HasMaxLength(256);
        builder.Property(s => s.PasswordCipher).IsRequired(false).HasMaxLength(1024);
        builder.Property(s => s.OwnFromEmail).IsRequired(false).HasMaxLength(254);
        builder.Property(s => s.OwnFromName).IsRequired(false).HasMaxLength(120);
        builder.Property(s => s.ReplyMode).IsRequired().HasConversion<string>().HasMaxLength(20);
        builder.Property(s => s.VerifiedAt).IsRequired(false);
        builder.Property(s => s.LastFailureAt).IsRequired(false);
        builder.Property(s => s.LastFailureCategory).IsRequired(false).HasMaxLength(50);
        builder.Property(s => s.NotifyOnNewMail).IsRequired();
        builder.Property(s => s.LastNewMailNotifiedAt).IsRequired(false);
        // How a change of a sent application is notified (D-144). The default is the digest, so the insert of the notification claim (which lists no such column) and an organizer
        // who never saved settings get it too.
        builder.Property(s => s.ChangeNotification).IsRequired().HasConversion<string>().HasMaxLength(20).HasDefaultValue(ChangeNotificationMode.Digest);
        // The signature (D-107) is a column added to a table with rows: the block of the event is on for the organizers who saved settings before it,
        // and the insert of the notification claim (which lists no signature column) gets the default too.
        builder.Property(s => s.SignatureHtml).IsRequired(false).HasMaxLength(EmailSignatureLimits.MaxLength);
        builder.Property(s => s.IncludeEventBlock).IsRequired().HasDefaultValue(true);
        builder.Property(s => s.UpdatedAt).IsRequired();

        builder.HasOne(s => s.Organizer)
            .WithOne()
            .HasForeignKey<OrganizerMailSettings>(s => s.OrganizerId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(s => s.OrganizerId).IsUnique();
    }
}
