using Tabormat.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tabormat.Infrastructure.Data.Configurations;

public class ApiKeyConfiguration : IEntityTypeConfiguration<ApiKey>
{
    public void Configure(EntityTypeBuilder<ApiKey> builder)
    {
        builder.ToTable("ApiKeys");

        builder.HasKey(k => k.Id);

        builder.Property(k => k.Name)
            .IsRequired()
            .HasMaxLength(ApiKey.NameMaxLength);

        builder.Property(k => k.KeyHash)
            .IsRequired()
            .HasMaxLength(ApiKey.HashLength);

        builder.Property(k => k.Access)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(20);

        builder.Property(k => k.SensitiveData)
            .IsRequired();

        builder.Property(k => k.CreatedAt)
            .IsRequired();

        builder.HasOne(k => k.User)
            .WithMany()
            .HasForeignKey(k => k.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        // The lookup of a presented key.
        builder.HasIndex(k => k.KeyHash)
            .IsUnique();

        builder.HasIndex(k => k.UserId);
    }
}
