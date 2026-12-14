using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class LoginResetGrantConfiguration : IEntityTypeConfiguration<LoginResetGrant>
{
    public void Configure(EntityTypeBuilder<LoginResetGrant> builder)
    {
        builder.ToTable("LoginResetGrants");

        builder.HasKey(g => new { g.AccountKey, g.ClientNetwork });

        builder.Property(g => g.AccountKey)
            .IsRequired()
            .HasMaxLength(64);

        builder.Property(g => g.ClientNetwork)
            .IsRequired()
            .HasMaxLength(64);

        builder.Property(g => g.ExpiresAt)
            .IsRequired();
    }
}
