using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class EmailSendLogConfiguration : IEntityTypeConfiguration<EmailSendLog>
{
    public void Configure(EntityTypeBuilder<EmailSendLog> builder)
    {
        builder.ToTable("EmailSendLogs");

        builder.HasKey(e => e.Id);

        builder.Property(e => e.Subject)
            .IsRequired()
            .HasMaxLength(200);

        builder.Property(e => e.Body)
            .IsRequired()
            .HasMaxLength(5000);

        builder.Property(e => e.RecipientCount)
            .IsRequired();

        builder.Property(e => e.SentAt)
            .IsRequired();

        builder.Property(e => e.FiltersJson)
            .IsRequired(false);

        builder.Property(e => e.ApplicationIdsJson)
            .IsRequired(false);

        builder.Property(e => e.CreatedAt)
            .IsRequired();

        builder.HasOne(e => e.Camp)
            .WithMany()
            .HasForeignKey(e => e.CampId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(e => e.SentByUser)
            .WithMany()
            .HasForeignKey(e => e.SentByUserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(e => e.EmailTemplate)
            .WithMany()
            .HasForeignKey(e => e.EmailTemplateId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(e => e.CampId);

        builder.HasIndex(e => e.SentByUserId);
    }
}
