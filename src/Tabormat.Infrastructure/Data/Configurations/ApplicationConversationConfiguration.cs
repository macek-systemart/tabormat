using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;

namespace Tabormat.Infrastructure.Data.Configurations;

public sealed class ApplicationConversationConfiguration : IEntityTypeConfiguration<ApplicationConversation>,
    IEntityTypeConfiguration<ConversationMessage>, IEntityTypeConfiguration<ConversationAttachment>,
    IEntityTypeConfiguration<ConversationReader>, IEntityTypeConfiguration<ConversationDraft>
{
    public void Configure(EntityTypeBuilder<ApplicationConversation> builder)
    {
        builder.HasKey(t => t.ApplicationId);
        builder.HasOne(t => t.Application).WithOne().HasForeignKey<ApplicationConversation>(t => t.ApplicationId).OnDelete(DeleteBehavior.Cascade);
        builder.Property(t => t.Status).HasConversion<string>().HasMaxLength(24);
        builder.HasIndex(t => new { t.LastMessageAt, t.ApplicationId });
        builder.HasIndex(t => new { t.Status, t.LastMessageAt, t.ApplicationId });
    }

    public void Configure(EntityTypeBuilder<ConversationMessage> builder)
    {
        builder.HasOne(m => m.Conversation).WithMany(t => t.Messages).HasForeignKey(m => m.ApplicationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(m => new { m.ApplicationId, m.Sequence }).IsUnique();
        builder.HasIndex(m => new { m.ApplicationId, m.AuthorId, m.ClientMessageId }).IsUnique();
        builder.Property(m => m.Body).HasMaxLength(ConversationLimits.BodyLength);
    }

    public void Configure(EntityTypeBuilder<ConversationAttachment> builder)
    {
        builder.HasOne(f => f.Message).WithMany(m => m.Attachments).HasForeignKey(f => f.MessageId).OnDelete(DeleteBehavior.Cascade);
        builder.Property(f => f.FileName).HasMaxLength(255);
        builder.Property(f => f.StoragePath).HasMaxLength(500);
        builder.Property(f => f.ContentType).HasMaxLength(100);
    }

    public void Configure(EntityTypeBuilder<ConversationReader> builder)
    {
        builder.HasKey(r => new { r.ApplicationId, r.UserId });
        builder.HasOne<ApplicationConversation>().WithMany(t => t.Readers).HasForeignKey(r => r.ApplicationId).OnDelete(DeleteBehavior.Cascade);
    }

    public void Configure(EntityTypeBuilder<ConversationDraft> builder)
    {
        builder.HasKey(d => d.ApplicationId);
        builder.HasOne<ApplicationConversation>().WithOne(t => t.Draft).HasForeignKey<ConversationDraft>(d => d.ApplicationId).OnDelete(DeleteBehavior.Cascade);
        builder.Property(d => d.Body).HasMaxLength(ConversationLimits.BodyLength);
    }
}
