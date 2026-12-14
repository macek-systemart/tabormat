using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tabormat.Domain.Entities;

namespace Tabormat.Infrastructure.Data.Configurations;

/// <summary>The tools of the MCP server the owner switched, by name; a tool without a row is on.</summary>
public class McpToolSettingConfiguration : IEntityTypeConfiguration<McpToolSetting>
{
    public void Configure(EntityTypeBuilder<McpToolSetting> builder)
    {
        builder.ToTable("McpToolSettings");

        builder.HasKey(s => s.ToolName);

        builder.Property(s => s.ToolName)
            .HasMaxLength(McpToolSetting.ToolNameMaxLength);

        builder.Property(s => s.Enabled)
            .IsRequired();

        builder.Property(s => s.UpdatedAt)
            .IsRequired();

        // The account that switched a tool may be erased; the switch stays.
        builder.HasOne(s => s.UpdatedBy)
            .WithMany()
            .HasForeignKey(s => s.UpdatedByUserId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
