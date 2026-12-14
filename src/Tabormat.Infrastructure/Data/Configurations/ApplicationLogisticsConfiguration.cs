using Tabormat.Shared.DTOs;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tabormat.Domain.Entities;

namespace Tabormat.Infrastructure.Data.Configurations;

/// <summary>The transport and the handover of the child of an application, and the adults who may collect it (D-145, D-146).</summary>
public class ApplicationLogisticsConfiguration : IEntityTypeConfiguration<ApplicationLogistics>
{
    public void Configure(EntityTypeBuilder<ApplicationLogistics> builder)
    {
        builder.ToTable("ApplicationLogistics");

        builder.HasKey(l => l.Id);

        builder.Property(l => l.OutboundOwnTransport).IsRequired().HasDefaultValue(false);

        builder.Property(l => l.ReturnOwnTransport).IsRequired().HasDefaultValue(false);

        builder.Property(l => l.Note).HasMaxLength(ApplicationLogistics.NoteMaxLength);

        builder.Property(l => l.EarlyPickupStatus).IsRequired().HasConversion<string>().HasMaxLength(20).HasDefaultValue(Tabormat.Shared.Enums.EarlyPickupStatus.None);

        builder.Property(l => l.EarlyPickupReason).HasMaxLength(ApplicationLogistics.EarlyPickupReasonMaxLength);

        builder.Property(l => l.SelfDepartureConsent).IsRequired().HasDefaultValue(false);

        builder.Property(l => l.SelfDepartureConsentVersion).IsRequired().HasDefaultValue(0);
        builder.Property(l => l.SelfDepartureConsentText).HasMaxLength(OrganizerConsentTextsLimits.MaxLength);

        builder.Property(l => l.CreatedAt).IsRequired();

        builder.Property(l => l.UpdatedAt).IsRequired();

        // One row per application; it dies with the application.
        builder.HasOne(l => l.Application)
            .WithMany()
            .HasForeignKey(l => l.ApplicationId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(l => l.ApplicationId).IsUnique();

        // An option that a child chose cannot be deleted (the service answers 409): the choice is not silently taken away. NoAction, not Restrict: the check waits for the end of the statement, so
        // deleting an event (which removes its options and the applications that chose them in one go) is not refused by the order of the cascades.
        builder.HasOne(l => l.OutboundOption)
            .WithMany()
            .HasForeignKey(l => l.OutboundOptionId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasOne(l => l.ReturnOption)
            .WithMany()
            .HasForeignKey(l => l.ReturnOptionId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(l => l.OutboundOptionId);

        builder.HasIndex(l => l.ReturnOptionId);

        builder.HasMany(l => l.AuthorizedPersons)
            .WithOne(p => p.ApplicationLogistics)
            .HasForeignKey(p => p.ApplicationLogisticsId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class AuthorizedPickupPersonConfiguration : IEntityTypeConfiguration<AuthorizedPickupPerson>
{
    public void Configure(EntityTypeBuilder<AuthorizedPickupPerson> builder)
    {
        builder.ToTable("AuthorizedPickupPersons");

        builder.HasKey(p => p.Id);

        builder.Property(p => p.Name).IsRequired().HasMaxLength(AuthorizedPickupPerson.NameMaxLength);

        builder.Property(p => p.Relationship).IsRequired().HasMaxLength(AuthorizedPickupPerson.RelationshipMaxLength);

        builder.Property(p => p.Phone).IsRequired().HasMaxLength(AuthorizedPickupPerson.PhoneMaxLength);

        builder.Property(p => p.SortOrder).IsRequired();
    }
}
