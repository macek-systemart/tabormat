using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class PasswordResetRequestConfiguration : IEntityTypeConfiguration<PasswordResetRequest>
{
    public void Configure(EntityTypeBuilder<PasswordResetRequest> builder)
    {
        builder.ToTable("PasswordResetRequests");

        builder.HasKey(r => r.Id);

        builder.Property(r => r.Email)
            .IsRequired()
            .HasMaxLength(256);

        builder.Property(r => r.RequestedAt)
            .IsRequired();

        builder.Property(r => r.NextAttemptAt)
            .IsRequired();

        builder.Property(r => r.ProcessedAt)
            .IsRequired(false);

        // Zpracování hledá čekající žádosti podle času dalšího pokusu.
        builder.HasIndex(r => r.NextAttemptAt)
            .HasFilter("\"ProcessedAt\" IS NULL");
    }
}
