using Tabormat.Shared.Enums;

namespace Tabormat.Application.Models;

/// <summary>
/// The mail the threads are read from: all mail of an organizer, or with <see cref="ApplicationId"/> only what belongs to that application (the e-mails sent about it, the messages assigned to it
/// and the answers to them). A thread only groups the messages; a message of the same thread that belongs elsewhere is not shown at the application.
/// </summary>
public sealed record MailThreadScope(Guid OrganizerId, Guid? ApplicationId = null);

/// <summary>Where a message of a thread is kept.</summary>
public enum MailThreadMessageSource
{
    /// <summary><c>InboundEmail</c>: a message of the mailbox.</summary>
    Received,

    /// <summary><c>InboundEmailReply</c>: an answer sent from the mailbox.</summary>
    Answer,

    /// <summary><c>ApplicationEmailLog</c>: an e-mail about an application. An answer is never read from here when its <see cref="Answer"/> is there.</summary>
    History
}

/// <summary>One message of a thread without its body: what the list and the order of the messages need.</summary>
public sealed class MailThreadRow
{
    public Guid Id { get; init; }

    public MailThreadMessageSource Source { get; init; }

    public Guid ThreadId { get; init; }

    public DateTime At { get; init; }

    /// <summary>The sender of a received message, otherwise the recipient.</summary>
    public string Address { get; init; } = string.Empty;

    public string? ContactFingerprint { get; init; }

    public string Name { get; init; } = string.Empty;

    public string Subject { get; init; } = string.Empty;

    /// <summary>The stored preview of a received message, otherwise the head of the text.</summary>
    public string Text { get; init; } = string.Empty;

    public bool IsRead { get; init; }

    public bool IsArchived { get; init; }

    public bool IsAutomatic { get; init; }

    public bool HasAttachments { get; init; }

    public SenderVerificationStatus? SenderVerification { get; init; }

    public Guid? CampId { get; init; }

    public string? CampName { get; init; }

    public Guid? ApplicationId { get; init; }

    public string? ApplicationChildName { get; init; }

    /// <summary>The identifier a sent message left with; one e-mail about several applications has a row of the history for each.</summary>
    public Guid? EmailMessageId { get; init; }

    /// <summary>The lines of the history that are this message too: the history of an application names it by them.</summary>
    public IReadOnlyList<Guid> HistoryIds { get; set; } = [];

    /// <summary>The <c>Reply-To</c> of a received message.</summary>
    public string? ReplyTo { get; init; }

    /// <summary>What was reported about the delivery of a sent message; null for a received one.</summary>
    public EmailDeliveryStatus? DeliveryStatus { get; init; }
}
