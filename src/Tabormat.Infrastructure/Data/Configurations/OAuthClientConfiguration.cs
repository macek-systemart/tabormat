using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class OAuthClientConfiguration : IEntityTypeConfiguration<OAuthClient>
{
    public void Configure(EntityTypeBuilder<OAuthClient> builder)
    {
        builder.ToTable("OAuthClients");

        // The client_id is the key: a generated value, or the https address of a metadata document. Anything longer than the maximum is refused before
        // it reaches the database (a longer value would overflow an index entry and answer 500).
        builder.HasKey(c => c.ClientId);

        builder.Property(c => c.ClientId)
            .HasMaxLength(OAuthClient.ClientIdMaxLength);

        builder.Property(c => c.Source)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(20);

        builder.Property(c => c.Name)
            .IsRequired()
            .HasMaxLength(OAuthClient.NameMaxLength);

        builder.Property(c => c.ClientUri)
            .HasMaxLength(OAuthClient.UriMaxLength);

        // text[]: at most 10 addresses of at most 2048 characters, all from the allowlist.
        builder.Property(c => c.RedirectUris)
            .IsRequired();

        builder.Property(c => c.CreatedAt)
            .IsRequired();

        // The cleanup looks for the clients nobody has used.
        builder.HasIndex(c => c.CreatedAt);
    }
}
