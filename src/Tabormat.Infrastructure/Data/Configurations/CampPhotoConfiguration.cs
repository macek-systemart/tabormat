using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tabormat.Domain.Entities;

namespace Tabormat.Infrastructure.Data.Configurations;

public sealed class CampPhotoConfiguration : IEntityTypeConfiguration<CampPhoto>
{
    public void Configure(EntityTypeBuilder<CampPhoto> builder)
    {
        builder.ToTable("CampPhotos");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.FilePath).HasMaxLength(500).IsRequired();
        builder.HasOne<Camp>().WithMany(c => c.Photos).HasForeignKey(p => p.CampId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(p => new { p.CampId, p.SortOrder }).IsUnique();
    }
}
