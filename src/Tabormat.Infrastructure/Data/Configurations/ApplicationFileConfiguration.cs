using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class ApplicationFileConfiguration : IEntityTypeConfiguration<ApplicationFile>
{
    public const int FileNameMaxLength = 255;

    public const int NoteMaxLength = 500;

    public void Configure(EntityTypeBuilder<ApplicationFile> builder)
    {
        builder.ToTable("ApplicationFiles");

        builder.HasKey(f => f.Id);

        builder.Property(f => f.FileName).IsRequired().HasMaxLength(FileNameMaxLength);
        builder.Property(f => f.ContentType).IsRequired().HasMaxLength(100);
        builder.Property(f => f.Size).IsRequired();
        builder.Property(f => f.StoragePath).IsRequired().HasMaxLength(500);
        builder.Property(f => f.Source).IsRequired().HasConversion<string>().HasMaxLength(20);
        builder.Property(f => f.Note).IsRequired(false).HasMaxLength(NoteMaxLength);
        builder.Property(f => f.CreatedAt).IsRequired();

        // Deleting the application (a parent's draft) takes its files with it; the files on the disk are deleted by the code that deletes the
        // application (AccountDeletionService), because the foreign key cannot reach the disk.
        builder.HasOne(f => f.Application)
            .WithMany()
            .HasForeignKey(f => f.ApplicationId)
            .OnDelete(DeleteBehavior.Cascade);

        // The file is a copy of its own: deleting the e-mail it came from leaves it where it is.
        builder.HasOne(f => f.SourceInboundEmail)
            .WithMany()
            .HasForeignKey(f => f.SourceInboundEmailId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(f => f.UploadedByUser)
            .WithMany()
            .HasForeignKey(f => f.UploadedByUserId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(f => new { f.ApplicationId, f.CreatedAt });

        builder.HasIndex(f => f.SourceInboundEmailId);
    }
}
