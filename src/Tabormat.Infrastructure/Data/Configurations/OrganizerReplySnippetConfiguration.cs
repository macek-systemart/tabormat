using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

/// <summary>The quick replies of an organizer (D-124).</summary>
public class OrganizerReplySnippetConfiguration : IEntityTypeConfiguration<OrganizerReplySnippet>
{
    public void Configure(EntityTypeBuilder<OrganizerReplySnippet> builder)
    {
        builder.ToTable("OrganizerReplySnippets");

        builder.HasKey(s => s.Id);

        builder.Property(s => s.Name)
            .IsRequired()
            .HasMaxLength(OrganizerReplySnippet.NameMaxLength);

        builder.Property(s => s.Body)
            .IsRequired()
            .HasMaxLength(OrganizerReplySnippet.BodyMaxLength);

        builder.Property(s => s.AiClientName)
            .HasMaxLength(OAuthClient.NameMaxLength);

        builder.Property(s => s.CreatedAt)
            .IsRequired();

        builder.Property(s => s.UpdatedAt)
            .IsRequired();

        // The replies live and die with the organizer (cascade).
        builder.HasOne(s => s.Organizer)
            .WithMany()
            .HasForeignKey(s => s.OrganizerId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(s => new { s.OrganizerId, s.SortOrder });
    }
}
