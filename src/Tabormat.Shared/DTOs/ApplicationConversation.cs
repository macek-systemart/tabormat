using System.ComponentModel.DataAnnotations;
using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public static class ConversationLimits
{
    public const int BodyLength = 10000;
    public const int MaxAttachments = 5;
    public const int MaxTotalBytes = 8 * 1024 * 1024;
    public const int MaxPageSize = 100;
}

public sealed class SendConversationMessageRequest
{
    public Guid ClientMessageId { get; set; }
    [StringLength(ConversationLimits.BodyLength)]
    public string? Body { get; set; }
    /// <summary>Set only by the owner confirming a particular AI draft, including when editing its text.</summary>
    public Guid? DraftVersion { get; set; }
}

public sealed class ConversationPositionRequest
{
    public int Sequence { get; set; }
}

public sealed record ConversationAttachmentResponse(Guid Id, [property: SensitiveData] string FileName, string ContentType, long Size);

public sealed record ConversationMessageResponse(
    Guid Id, int Sequence, DateTime CreatedAt, bool FromOrganizer, bool IsMine,
    [property: SensitiveData] string? Body, List<ConversationAttachmentResponse> Attachments);

public sealed record ConversationDraftResponse(
    Guid Version, int LastSequence, DateTime CreatedAt, [property: SensitiveData] string Body);

/// <summary>Messages in ascending order. Without a cursor the page ends at LastSequence. Neither polling nor fetching history marks anything read.</summary>
public sealed record ApplicationConversationResponse(
    ConversationStatus? Status, bool CanSend, int LastSequence, int LastReadSequence, int UnreadCount,
    bool HasOlder, bool HasNewer, List<ConversationMessageResponse> Messages, [property: SensitiveData] ConversationDraftResponse? Draft);

public sealed record ConversationQueueItemResponse(
    Guid ApplicationId, Guid CampId, string CampName, [property: SensitiveData] string? ChildName, DateTime LastMessageAt,
    ConversationStatus Status, int LastSequence, int UnreadCount, bool CanSend);

/// <summary>Total is filtered; the unread and needs-reply counts cover the whole organizer (or the selected camp).</summary>
public sealed record ConversationQueueResponse(
    List<ConversationQueueItemResponse> Items, int Total, int Page, int PageSize, int UnreadThreads, int NeedsReply);

public sealed record ParentConversationUnreadResponse(Guid ApplicationId, int UnreadCount);
