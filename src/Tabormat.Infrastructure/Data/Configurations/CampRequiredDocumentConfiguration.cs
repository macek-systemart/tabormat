using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class CampRequiredDocumentConfiguration : IEntityTypeConfiguration<CampRequiredDocument>
{
    public void Configure(EntityTypeBuilder<CampRequiredDocument> builder)
    {
        builder.ToTable("CampRequiredDocuments");

        builder.HasKey(d => d.Id);

        builder.Property(d => d.Name)
            .IsRequired()
            .HasMaxLength(100);

        builder.Property(d => d.Description)
            .HasMaxLength(500);

        builder.Property(d => d.DocumentType)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(30)
            .HasDefaultValue(DocumentType.Jine);

        builder.Property(d => d.SubmissionRequired)
            .IsRequired()
            .HasDefaultValue(true);

        builder.Property(d => d.AllowedFileTypes)
            .IsRequired();

        builder.Property(d => d.ValidityMonths)
            .IsRequired(false);

        builder.Property(d => d.RequiresOriginal)
            .IsRequired()
            .HasDefaultValue(false);

        builder.Property(d => d.RequiresIssueDate)
            .IsRequired()
            .HasDefaultValue(false);

        builder.Property(d => d.CreatedAt)
            .IsRequired();

        builder.HasOne(d => d.Camp)
            .WithMany()
            .HasForeignKey(d => d.CampId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(d => d.CampId);
    }
}
