using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

/// <summary>The changes an AI assistant proposed and a person has not decided yet, or decided in the last 30 days (D-123).</summary>
public class McpProposalConfiguration : IEntityTypeConfiguration<McpProposal>
{
    public void Configure(EntityTypeBuilder<McpProposal> builder)
    {
        builder.ToTable("McpProposals");

        builder.HasKey(p => p.Id);

        builder.Property(p => p.ClientName)
            .IsRequired()
            .HasMaxLength(OAuthClient.NameMaxLength);

        builder.Property(p => p.Kind)
            .IsRequired()
            .HasMaxLength(McpProposal.KindMaxLength);

        builder.Property(p => p.TargetType)
            .HasMaxLength(McpProposal.TargetTypeMaxLength);

        builder.Property(p => p.Payload)
            .IsRequired()
            .HasMaxLength(McpProposal.PayloadMaxLength);

        builder.Property(p => p.TargetFingerprint)
            .IsRequired()
            .HasMaxLength(McpProposal.FingerprintMaxLength);

        builder.Property(p => p.Status)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(10);

        builder.Property(p => p.CreatedAt)
            .IsRequired();

        // A deleted user takes the proposals along. There is no key to the grant: a grant is purged earlier than a proposal.
        builder.HasOne(p => p.User)
            .WithMany()
            .HasForeignKey(p => p.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        // "The proposals of the user, the waiting first" and the retention (oldest first).
        builder.HasIndex(p => new { p.UserId, p.Status, p.CreatedAt });

        builder.HasIndex(p => p.CreatedAt);
    }
}
