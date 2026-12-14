using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class CampEmailTemplateConfiguration : IEntityTypeConfiguration<CampEmailTemplate>
{
    public void Configure(EntityTypeBuilder<CampEmailTemplate> builder)
    {
        builder.ToTable("CampEmailTemplates");

        builder.HasKey(t => t.Id);

        builder.Property(t => t.Subject)
            .IsRequired()
            .HasMaxLength(200);

        builder.Property(t => t.Body)
            .IsRequired()
            .HasMaxLength(10000);

        builder.Property(t => t.IsHtmlMode)
            .IsRequired()
            .HasDefaultValue(false);

        builder.Property(t => t.IsActive)
            .IsRequired()
            .HasDefaultValue(true);

        builder.Property(t => t.CreatedAt)
            .IsRequired();

        builder.Property(t => t.UpdatedAt)
            .IsRequired();

        builder.HasOne(t => t.Camp)
            .WithMany()
            .HasForeignKey(t => t.CampId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(t => t.EmailTemplate)
            .WithMany()
            .HasForeignKey(t => t.EmailTemplateId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(t => new { t.CampId, t.EmailTemplateId })
            .IsUnique();
    }
}
