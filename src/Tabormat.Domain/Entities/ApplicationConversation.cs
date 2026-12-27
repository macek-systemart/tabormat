using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

/// <summary>Created with the first message. The application row serializes all changes, including that first insert.</summary>
public sealed class ApplicationConversation
{
    public Guid ApplicationId { get; set; }
    public Application Application { get; set; } = null!;
    public ConversationStatus Status { get; set; }
    public int LastSequence { get; set; }
    public DateTime LastMessageAt { get; set; }
    public DateTime? ParentNotifiedAt { get; set; }
    public DateTime? OrganizerNotifiedAt { get; set; }
    public List<ConversationMessage> Messages { get; set; } = [];
    public List<ConversationReader> Readers { get; set; } = [];
    public ConversationDraft? Draft { get; set; }
}

public sealed class ConversationMessage
{
    public Guid Id { get; set; }
    public Guid ApplicationId { get; set; }
    public ApplicationConversation Conversation { get; set; } = null!;
    public int Sequence { get; set; }
    public Guid AuthorId { get; set; }
    public bool FromOrganizer { get; set; }
    public Guid ClientMessageId { get; set; }
    public byte[] RequestHash { get; set; } = [];
    public DateTime CreatedAt { get; set; }
    public string? Body { get; set; }
    public List<ConversationAttachment> Attachments { get; set; } = [];
}

public sealed class ConversationAttachment
{
    public Guid Id { get; set; }
    public Guid MessageId { get; set; }
    public ConversationMessage Message { get; set; } = null!;
    public string FileName { get; set; } = string.Empty;
    public string StoragePath { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long Size { get; set; }
}

public sealed class ConversationReader
{
    public Guid ApplicationId { get; set; }
    public Guid UserId { get; set; }
    public int LastReadSequence { get; set; }
}

/// <summary>Private to the owner who granted access. Never a message or part of the shared timeline.</summary>
public sealed class ConversationDraft
{
    public Guid ApplicationId { get; set; }
    public Guid OwnerId { get; set; }
    public Guid Version { get; set; }
    public int LastSequence { get; set; }
    public string Body { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}
