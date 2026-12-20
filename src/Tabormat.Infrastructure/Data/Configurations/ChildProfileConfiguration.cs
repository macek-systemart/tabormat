using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tabormat.Domain.Entities;
using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Infrastructure.Data.Configurations;

public sealed class ChildProfileConfiguration : IEntityTypeConfiguration<ChildProfile>, IEntityTypeConfiguration<ChildProfileLink>
{
    public void Configure(EntityTypeBuilder<ChildProfile> builder)
    {
        builder.HasKey(p => p.Id);
        builder.HasOne<User>().WithMany().HasForeignKey(p => p.ParentId).OnDelete(DeleteBehavior.Cascade);
        builder.Property(p => p.FirstName).HasMaxLength(50);
        builder.Property(p => p.LastName).HasMaxLength(50);
        builder.Property(p => p.Gender).HasConversion<string>().HasMaxLength(50);
        builder.Property(p => p.Nationality).HasMaxLength(2);
    }

    public void Configure(EntityTypeBuilder<ChildProfileLink> builder)
    {
        builder.HasKey(l => l.ApplicationId);
        builder.HasOne(l => l.Application).WithOne().HasForeignKey<ChildProfileLink>(l => l.ApplicationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(l => l.Profile).WithMany().HasForeignKey(l => l.ChildProfileId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<CampApplication>().WithMany().HasForeignKey(l => l.SourceApplicationId).OnDelete(DeleteBehavior.SetNull);
    }
}
