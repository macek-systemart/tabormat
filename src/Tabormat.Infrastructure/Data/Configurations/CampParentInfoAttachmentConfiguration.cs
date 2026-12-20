using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tabormat.Domain.Entities;

namespace Tabormat.Infrastructure.Data.Configurations;

public class CampParentInfoAttachmentConfiguration : IEntityTypeConfiguration<CampParentInfoAttachment>
{
    public void Configure(EntityTypeBuilder<CampParentInfoAttachment> builder)
    {
        builder.ToTable("CampParentInfoAttachments");
        builder.HasKey(f => f.Id);
        builder.Property(f => f.FileName).IsRequired().HasMaxLength(255);
        builder.Property(f => f.StoragePath).IsRequired().HasMaxLength(500);
        builder.HasOne<Camp>().WithMany().HasForeignKey(f => f.CampId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(f => new { f.CampId, f.CreatedAt });
    }
}
