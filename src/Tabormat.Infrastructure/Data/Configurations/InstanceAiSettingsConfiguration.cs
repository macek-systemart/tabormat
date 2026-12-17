using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tabormat.Domain.Entities;

namespace Tabormat.Infrastructure.Data.Configurations;

/// <summary>The one row of the choices of the owner about the AI assistant (MCP on or off, the automatic use of proposals, the access to every value).</summary>
public class InstanceAiSettingsConfiguration : IEntityTypeConfiguration<InstanceAiSettings>
{
    public const string SingleRowConstraint = "CK_InstanceAiSettings_SingleRow";

    /// <summary>The time of the seeded row: a constant, so the model does not change with every build.</summary>
    private static readonly DateTime Seeded = new(2026, 12, 12, 0, 0, 0, DateTimeKind.Utc);

    public void Configure(EntityTypeBuilder<InstanceAiSettings> builder)
    {
        builder.ToTable("InstanceAiSettings", table => table.HasCheckConstraint(SingleRowConstraint, $"\"Id\" = {InstanceAiSettings.SingleId}"));

        builder.HasKey(s => s.Id);

        builder.Property(s => s.Id)
            .ValueGeneratedNever();

        builder.Property(s => s.McpEnabled)
            .IsRequired();

        builder.Property(s => s.AutoApplyProposals)
            .IsRequired();

        builder.Property(s => s.AllowSensitiveData)
            .IsRequired();

        builder.Property(s => s.UpdatedAt)
            .IsRequired();

        // The account that switched the automatic use may be erased; the choice stays.
        builder.HasOne(s => s.AutoApplyChangedBy)
            .WithMany()
            .HasForeignKey(s => s.AutoApplyChangedByUserId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasData(new InstanceAiSettings
        {
            Id = InstanceAiSettings.SingleId,
            McpEnabled = true,
            AutoApplyProposals = false,
            AllowSensitiveData = false,
            UpdatedAt = Seeded,
        });
    }
}
