using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>A conversation with a page of its messages.</summary>
public class MailThreadResponse
{
    public MailThreadSummaryResponse Thread { get; set; } = new();

    /// <summary>The messages, the newest first: the first page is the end of the conversation.</summary>
    public PaginatedResponse<MailThreadMessageResponse> Messages { get; set; } = new();

    /// <summary>
    /// Other threads with the same counterparty and the same subject (without "Re:" and "Fwd:"), the newest first, at most 5: a mail client that leaves the headers
    /// out starts a new thread. A hint to show and nothing more: no message is moved or assigned by it. Empty in the threads of an application.
    /// </summary>
    public List<MailThreadSummaryResponse> Related { get; set; } = [];
}

/// <summary>One message of a conversation: an e-mail of the mailbox, an answer sent from it, or an e-mail the platform sent about an application.</summary>
public class MailThreadMessageResponse
{
    /// <summary>The identifier of the message. Of a received one it is the e-mail of the mailbox (the endpoints of the mailbox take it).</summary>
    public Guid Id { get; set; }

    public MailDirection Direction { get; set; }

    /// <summary>When it was received or sent.</summary>
    public DateTime At { get; set; }

    /// <summary>The sender of a received message; empty for a sent one.</summary>
    public string FromAddress { get; set; } = string.Empty;

    public string FromName { get; set; } = string.Empty;

    /// <summary>Whom it was addressed to: the header of a received message, the address a sent one went to.</summary>
    public string To { get; set; } = string.Empty;

    public string Subject { get; set; } = string.Empty;

    /// <summary>The plain text; null when it is not kept (<see cref="IsTextStored"/>).</summary>
    public string? TextBody { get; set; }

    /// <summary>False for an e-mail sent before the version 1.1.0, whose text was not kept, and for an answer to a message deleted from the mailbox.</summary>
    public bool IsTextStored { get; set; }

    /// <summary>Sanitized HTML of a received message for the sandboxed frame; null when it has none. Sensitive as a whole like <see cref="InboxMessageDetailResponse.SafeHtml"/>.</summary>
    [SensitiveData]
    public string? SafeHtml { get; set; }

    public List<MailThreadAttachmentResponse> Attachments { get; set; } = [];

    // ---- a received message ----

    public bool IsRead { get; set; }

    public bool IsArchived { get; set; }

    /// <summary>An automatic message (a bounce, an auto-reply, bulk mail): it is not answered.</summary>
    public bool IsAutomatic { get; set; }

    /// <summary>The reply endpoint of the mailbox takes the message. False for a sent one.</summary>
    public bool CanReply { get; set; }

    /// <summary>The address a reply goes to: the first valid address of <c>Reply-To</c>, otherwise the sender; null when there is none.</summary>
    public string? ReplyAddress { get; set; }

    /// <summary>
    /// <see cref="ReplyAddress"/> came into the conversation with this message: nothing in it was sent there and it did not begin with it. The sender chooses that address himself, so a reply to it
    /// may go to somebody else than the one the conversation is with. False for a sent message.
    /// </summary>
    public bool IsNewAddress { get; set; }

    /// <summary>Null for a sent message.</summary>
    public SenderVerificationStatus? SenderVerification { get; set; }

    public string? SenderVerificationReason { get; set; }

    /// <summary>The message has the <c>Message-ID</c> of another message of the mailbox (a forgery or a copy): the page warns about it.</summary>
    public bool HasMessageIdConflict { get; set; }

    /// <summary>An AI assistant left a reply to this message that nobody has sent yet; the detail of the message has it.</summary>
    public bool HasAiReplyDraft { get; set; }

    // ---- a sent message ----

    /// <summary>The received message this one answers; null for the others.</summary>
    public Guid? AnswersMessageId { get; set; }

    /// <summary>The kind of an e-mail sent about an application; null for an answer from the mailbox and for a received message.</summary>
    public ApplicationEmailType? EmailType { get; set; }

    /// <summary>The account that sent it; null when the platform did.</summary>
    public string? SentByUserName { get; set; }

    /// <summary>What was reported about the delivery; null for a received message.</summary>
    public EmailDeliveryStatus? DeliveryStatus { get; set; }

    // ---- both ----

    /// <summary>How a received message was assigned; <c>None</c> for a sent one.</summary>
    public InboundAssignmentSource AssignmentSource { get; set; }

    public Guid? CampId { get; set; }

    public string? CampName { get; set; }

    public Guid? ApplicationId { get; set; }

    public string? ApplicationChildName { get; set; }
}

/// <summary>A file of a message. Only those of a received one are kept: they are downloaded and saved from the mailbox by <see cref="Id"/>.</summary>
public class MailThreadAttachmentResponse
{
    /// <summary>The attachment of the e-mail of the mailbox; null for a sent message, whose files are not kept.</summary>
    public Guid? Id { get; set; }

    public string FileName { get; set; } = string.Empty;

    public string? ContentType { get; set; }

    /// <summary>Null when the size is not known (an e-mail sent about an application keeps only the names).</summary>
    public long? Size { get; set; }

    /// <summary>A part of the body (an image the HTML refers to by <c>cid:</c>).</summary>
    public bool IsInline { get; set; }
}
