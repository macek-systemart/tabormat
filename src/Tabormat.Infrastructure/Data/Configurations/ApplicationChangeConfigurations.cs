using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tabormat.Domain.Entities;

namespace Tabormat.Infrastructure.Data.Configurations;

/// <summary>The requests of a parent to correct the core of a sent application (D-144).</summary>
public class ApplicationChangeRequestConfiguration : IEntityTypeConfiguration<ApplicationChangeRequest>
{
    public void Configure(EntityTypeBuilder<ApplicationChangeRequest> builder)
    {
        builder.ToTable("ApplicationChangeRequests");

        builder.HasKey(r => r.Id);

        builder.Property(r => r.Status).IsRequired().HasConversion<string>().HasMaxLength(20);

        builder.Property(r => r.Note).HasMaxLength(ApplicationChangeRequest.NoteMaxLength);

        builder.Property(r => r.FirstName).HasMaxLength(50);

        builder.Property(r => r.LastName).HasMaxLength(50);

        builder.Property(r => r.BirthNumber).HasMaxLength(20);

        builder.Property(r => r.BirthNumberRequested).IsRequired().HasDefaultValue(false);

        builder.Property(r => r.HealthInsuranceCompanyOther).HasMaxLength(100);

        builder.Property(r => r.HealthInsuranceRequested).IsRequired().HasDefaultValue(false);

        builder.Property(r => r.DecisionNote).HasMaxLength(ApplicationChangeRequest.DecisionNoteMaxLength);

        builder.Property(r => r.CreatedAt).IsRequired();

        // The request dies with the application.
        builder.HasOne(r => r.Application)
            .WithMany()
            .HasForeignKey(r => r.ApplicationId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(r => new { r.ApplicationId, r.Status });

        builder.HasIndex(r => r.Status);
    }
}

/// <summary>The history of the changes of a sent application: who, when and which field (D-144).</summary>
public class ApplicationChangeLogConfiguration : IEntityTypeConfiguration<ApplicationChangeLog>
{
    public void Configure(EntityTypeBuilder<ApplicationChangeLog> builder)
    {
        builder.ToTable("ApplicationChangeLogs");

        builder.HasKey(l => l.Id);

        builder.Property(l => l.ChangedAt).IsRequired();

        builder.Property(l => l.Actor).IsRequired().HasConversion<string>().HasMaxLength(20);

        builder.Property(l => l.FieldKey).IsRequired().HasMaxLength(ApplicationChangeLog.FieldKeyMaxLength);

        builder.Property(l => l.FieldLabel).IsRequired().HasMaxLength(ApplicationChangeLog.FieldLabelMaxLength);

        builder.Property(l => l.OldValue).HasMaxLength(ApplicationChangeLog.ValueMaxLength);

        builder.Property(l => l.NewValue).HasMaxLength(ApplicationChangeLog.ValueMaxLength);

        builder.Property(l => l.ValuesHidden).IsRequired().HasDefaultValue(false);

        // The log dies with the application.
        builder.HasOne(l => l.Application)
            .WithMany()
            .HasForeignKey(l => l.ApplicationId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(l => new { l.ApplicationId, l.ChangedAt });

        // The digest reads what nobody has been told about yet.
        builder.HasIndex(l => l.NotifiedAt);
    }
}
