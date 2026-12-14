using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class ApplicationDocumentConfiguration : IEntityTypeConfiguration<ApplicationDocument>
{
    public void Configure(EntityTypeBuilder<ApplicationDocument> builder)
    {
        builder.ToTable("ApplicationDocuments");

        builder.HasKey(d => d.Id);

        builder.Property(d => d.FileName)
            .IsRequired()
            .HasMaxLength(256);

        builder.Property(d => d.StoragePath)
            .IsRequired()
            .HasMaxLength(500);

        builder.Property(d => d.FileSize)
            .IsRequired();

        builder.Property(d => d.ContentType)
            .IsRequired()
            .HasMaxLength(100);

        builder.Property(d => d.Status)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(50)
            .HasDefaultValue(ApplicationDocumentStatus.PendingReview);

        builder.Property(d => d.ReviewComment)
            .IsRequired(false)
            .HasMaxLength(500);

        builder.Property(d => d.ReviewedAt)
            .IsRequired(false);

        builder.Property(d => d.ReviewedByUserId)
            .IsRequired(false);

        builder.Property(d => d.UploadedAt)
            .IsRequired();

        builder.Property(d => d.CreatedAt)
            .IsRequired();

        builder.Property(d => d.UpdatedAt)
            .IsRequired();

        builder.HasOne(d => d.Application)
            .WithMany()
            .HasForeignKey(d => d.ApplicationId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(d => d.RequiredDocument)
            .WithMany()
            .HasForeignKey(d => d.RequiredDocumentId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(d => d.ReviewedByUser)
            .WithMany()
            .HasForeignKey(d => d.ReviewedByUserId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.Property(d => d.UploadedByUserId)
            .IsRequired(false);

        builder.HasOne(d => d.UploadedByUser)
            .WithMany()
            .HasForeignKey(d => d.UploadedByUserId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.Property(d => d.IssuedOn)
            .IsRequired(false);

        builder.Property(d => d.ValidityAcceptedAt)
            .IsRequired(false);

        builder.Property(d => d.OriginalPresentedAt)
            .IsRequired(false);

        builder.Property(d => d.OriginalReturnedAt)
            .IsRequired(false);

        builder.HasOne(d => d.ValidityAcceptedByUser)
            .WithMany()
            .HasForeignKey(d => d.ValidityAcceptedByUserId)
            .OnDelete(DeleteBehavior.SetNull);

        // A reused document is a copy: when the source goes (the application of the earlier event is deleted) the copy stays and only forgets where it came from.
        builder.HasOne<ApplicationDocument>()
            .WithMany()
            .HasForeignKey(d => d.ReusedFromDocumentId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(d => d.ApplicationId);

        builder.HasIndex(d => d.Status);
    }
}
