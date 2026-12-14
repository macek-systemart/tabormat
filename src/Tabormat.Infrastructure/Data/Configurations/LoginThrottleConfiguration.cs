using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class LoginThrottleConfiguration : IEntityTypeConfiguration<LoginThrottle>
{
    public void Configure(EntityTypeBuilder<LoginThrottle> builder)
    {
        builder.ToTable("LoginThrottles");

        // Primární klíč (AccountKey, ClientNetwork) slouží i jako index pro dotazy podle e-mailu (reset hesla).
        builder.HasKey(t => new { t.AccountKey, t.ClientNetwork });

        builder.Property(t => t.AccountKey)
            .IsRequired()
            .HasMaxLength(64);

        builder.Property(t => t.ClientNetwork)
            .IsRequired()
            .HasMaxLength(64);

        builder.Property(t => t.WindowStart)
            .IsRequired();

        builder.Property(t => t.LockedUntil)
            .IsRequired(false);
    }
}
