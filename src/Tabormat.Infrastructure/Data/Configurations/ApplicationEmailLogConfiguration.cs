using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class ApplicationEmailLogConfiguration : IEntityTypeConfiguration<ApplicationEmailLog>
{
    public void Configure(EntityTypeBuilder<ApplicationEmailLog> builder)
    {
        builder.ToTable("ApplicationEmailLogs");

        builder.HasKey(e => e.Id);

        builder.Property(e => e.Subject)
            .IsRequired()
            .HasMaxLength(500);

        builder.Property(e => e.BodyPreview)
            .IsRequired()
            .HasMaxLength(500);

        builder.Property(e => e.BodyText)
            .IsRequired(false);

        builder.Property(e => e.AttachmentNames)
            .IsRequired(false);

        builder.Property(e => e.EmailType)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(50);

        builder.Property(e => e.MailTarget)
            .HasConversion<string>()
            .HasMaxLength(20)
            .HasDefaultValue(ParentMailTarget.Account);

        builder.Property(e => e.SentAt)
            .IsRequired();

        builder.Property(e => e.SentByUserId)
            .IsRequired(false);

        builder.Property(e => e.TemplateCode)
            .IsRequired(false)
            .HasMaxLength(100);

        builder.Property(e => e.EmailMessageId)
            .IsRequired(false);

        // The database default is the first member of the enum: the rows that exist before the column are Unknown and no report will ever come for
        // them. (A default that differed from the CLR default would make EF leave out an insert of that very member and the database default win.)
        builder.Property(e => e.DeliveryStatus)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(20)
            .HasDefaultValue(EmailDeliveryStatus.Unknown);

        builder.Property(e => e.ProviderMessageId)
            .IsRequired(false)
            .HasMaxLength(128);

        builder.HasOne(e => e.Application)
            .WithMany()
            .HasForeignKey(e => e.ApplicationId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(e => e.SentByUser)
            .WithMany()
            .HasForeignKey(e => e.SentByUserId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(e => e.ApplicationId);

        builder.HasIndex(e => e.SentAt);

        builder.HasIndex(e => e.EmailMessageId);

        builder.HasIndex(e => e.ThreadKey);

        // E3 matches a reply by the id the provider gave the message.
        builder.HasIndex(e => e.ProviderMessageId);
    }
}
