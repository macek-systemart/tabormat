using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class InstanceAuditEntryConfiguration : IEntityTypeConfiguration<InstanceAuditEntry>
{
    public void Configure(EntityTypeBuilder<InstanceAuditEntry> builder)
    {
        builder.ToTable("InstanceAuditEntries");

        builder.HasKey(e => e.Id);

        builder.Property(e => e.CreatedAt)
            .IsRequired();

        builder.Property(e => e.Action)
            .IsRequired()
            .HasMaxLength(InstanceAuditEntry.ActionMaxLength);

        builder.Property(e => e.Detail)
            .HasMaxLength(InstanceAuditEntry.DetailMaxLength);

        builder.Property(e => e.ClientNetwork)
            .HasMaxLength(InstanceAuditEntry.ClientNetworkMaxLength);

        // The record of the instance outlives the account that acted: a deleted user leaves the entry without its user.
        builder.HasOne(e => e.User)
            .WithMany()
            .HasForeignKey(e => e.UserId)
            .OnDelete(DeleteBehavior.SetNull);

        // "The latest actions" of the page of backups (newest first) and the retention (oldest first).
        builder.HasIndex(e => e.CreatedAt);
    }
}
