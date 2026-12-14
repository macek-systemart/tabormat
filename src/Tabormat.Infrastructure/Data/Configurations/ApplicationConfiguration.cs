using Tabormat.Shared.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Infrastructure.Data.Configurations;

public class ApplicationConfiguration : IEntityTypeConfiguration<CampApplication>
{
    public void Configure(EntityTypeBuilder<CampApplication> builder)
    {
        builder.ToTable("Applications");

        builder.HasKey(a => a.Id);

        builder.Property(a => a.Status)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(50)
            .HasDefaultValue(ApplicationStatus.New);

        builder.Property(a => a.SubmittedAt)
            .IsRequired(false);

        // Rejected while it waited for a place (D-133); every application that exists before the migration was not.
        builder.Property(a => a.RejectedFromWaitlist)
            .IsRequired()
            .HasDefaultValue(false);

        builder.Property(a => a.RejectionReason)
            .IsRequired(false)
            .HasMaxLength(500);

        builder.Property(a => a.CompletionMessage)
            .IsRequired(false)
            .HasMaxLength(1000);

        builder.Property(a => a.CreatedAt)
            .IsRequired();

        builder.Property(a => a.UpdatedAt)
            .IsRequired();

        // Npgsql mapuje uint row version na systémový sloupec xmin (žádný nový sloupec v tabulce)
        builder.Property(a => a.Version)
            .IsRowVersion();

        builder.HasOne(a => a.Camp)
            .WithMany()
            .HasForeignKey(a => a.CampId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(a => a.Parent)
            .WithMany()
            .HasForeignKey(a => a.ParentId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(a => a.CampId);

        builder.HasIndex(a => a.ParentId);
    }
}
