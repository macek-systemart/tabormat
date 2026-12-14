using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class McpAuditEntryConfiguration : IEntityTypeConfiguration<McpAuditEntry>
{
    public void Configure(EntityTypeBuilder<McpAuditEntry> builder)
    {
        builder.ToTable("McpAuditEntries");

        builder.HasKey(e => e.Id);

        builder.Property(e => e.ClientName)
            .IsRequired()
            .HasMaxLength(OAuthClient.NameMaxLength);

        builder.Property(e => e.Tool)
            .IsRequired()
            .HasMaxLength(McpAuditEntry.ToolMaxLength);

        builder.Property(e => e.TargetType)
            .HasMaxLength(McpAuditEntry.TargetTypeMaxLength);

        builder.Property(e => e.Outcome)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(10);

        builder.Property(e => e.Reason)
            .HasMaxLength(McpAuditEntry.ReasonMaxLength);

        builder.Property(e => e.CreatedAt)
            .IsRequired();

        // A deleted user takes the entries along. There is no key to the grant or the client (see the entity): they are purged earlier than the entry.
        builder.HasOne(e => e.User)
            .WithMany()
            .HasForeignKey(e => e.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        // "The latest actions of my AI applications" (newest first) and the retention (oldest first).
        builder.HasIndex(e => new { e.UserId, e.CreatedAt });

        builder.HasIndex(e => e.CreatedAt);
    }
}
