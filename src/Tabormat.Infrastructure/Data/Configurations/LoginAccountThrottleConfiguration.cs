using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class LoginAccountThrottleConfiguration : IEntityTypeConfiguration<LoginAccountThrottle>
{
    public void Configure(EntityTypeBuilder<LoginAccountThrottle> builder)
    {
        builder.ToTable("LoginAccountThrottles");

        builder.HasKey(t => t.AccountKey);

        builder.Property(t => t.AccountKey)
            .IsRequired()
            .HasMaxLength(64);

        builder.Property(t => t.WindowStart)
            .IsRequired();
    }
}
