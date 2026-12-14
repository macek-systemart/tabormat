using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

/// <summary>An offer of a place to a waiting application (D-129).</summary>
public class WaitlistOfferConfiguration : IEntityTypeConfiguration<WaitlistOffer>
{
    public void Configure(EntityTypeBuilder<WaitlistOffer> builder)
    {
        builder.ToTable("WaitlistOffers");

        builder.HasKey(o => o.Id);

        builder.Property(o => o.OfferedAt)
            .IsRequired();

        builder.Property(o => o.ExpiresAt)
            .IsRequired();

        builder.Property(o => o.Status)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(20);

        builder.Property(o => o.ClosedAt)
            .IsRequired(false);

        builder.Property(o => o.OfferedByUserId)
            .IsRequired(false);

        // Npgsql maps the uint row version onto the system column xmin (no new column in the table), as for the application.
        builder.Property(o => o.Version)
            .IsRowVersion();

        // The offers go with the application (deleting a draft, also by the erasure of a parent's account).
        builder.HasOne(o => o.Application)
            .WithMany()
            .HasForeignKey(o => o.ApplicationId)
            .OnDelete(DeleteBehavior.Cascade);

        // A deleted user leaves the offer as it is: who offered is a name in the history, not a reason to lose the history.
        builder.HasOne(o => o.OfferedByUser)
            .WithMany()
            .HasForeignKey(o => o.OfferedByUserId)
            .OnDelete(DeleteBehavior.SetNull);

        // At most one open offer per application, held by the database (two offers racing in two requests: the second fails).
        builder.HasIndex(o => o.ApplicationId, "IX_WaitlistOffers_ApplicationId_Pending")
            .IsUnique()
            .HasFilter("\"Status\" = 'Pending'");

        // The background service reads the open offers that are due; the history of one application is read by its id.
        builder.HasIndex(o => new { o.Status, o.ExpiresAt });

        // Named, because a second index on the same column that is not named would be the first one again (EF merges them): the history needs its own, not the filtered unique one.
        builder.HasIndex(o => o.ApplicationId, "IX_WaitlistOffers_ApplicationId");
    }
}
