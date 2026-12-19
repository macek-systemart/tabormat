using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tabormat.Domain.Entities;

namespace Tabormat.Infrastructure.Data.Configurations;

/// <summary>The one row of how parents sign in besides the password (the OAuth client of the organization's Google project).</summary>
public class InstanceSignInSettingsConfiguration : IEntityTypeConfiguration<InstanceSignInSettings>
{
    public const string SingleRowConstraint = "CK_InstanceSignInSettings_SingleRow";

    /// <summary>The time of the seeded row: a constant, so the model does not change with every build.</summary>
    private static readonly DateTime Seeded = new(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc);

    public void Configure(EntityTypeBuilder<InstanceSignInSettings> builder)
    {
        builder.ToTable("InstanceSignInSettings", table => table.HasCheckConstraint(SingleRowConstraint, $"\"Id\" = {InstanceSignInSettings.SingleId}"));

        builder.HasKey(s => s.Id);

        builder.Property(s => s.Id)
            .ValueGeneratedNever();

        builder.Property(s => s.GoogleClientId)
            .HasMaxLength(InstanceSignInSettings.ClientIdMaxLength);

        builder.Property(s => s.GoogleClientSecretCipher)
            .HasMaxLength(1024);

        builder.Property(s => s.UpdatedAt)
            .IsRequired();

        builder.HasData(new InstanceSignInSettings
        {
            Id = InstanceSignInSettings.SingleId,
            UpdatedAt = Seeded,
        });
    }
}
