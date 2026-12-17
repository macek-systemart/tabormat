using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Components.Organizer.Inbox;

/// <summary>
/// Messages of other endpoints as the messages of a conversation, so <see cref="MailThreadMessage"/> shows them too: the e-mail the page was opened with when its conversation did not load, and
/// the history of the e-mails sent about an application, which is all the admin gets (the mailbox and its threads are the organizer's).
/// </summary>
internal static class MailThreadMapping
{
    public static MailThreadMessageResponse ToThreadMessage(this InboxMessageDetailResponse message) => new()
    {
        Id = message.Id,
        Direction = MailDirection.Received,
        At = message.ReceivedAt,
        FromAddress = message.FromAddress,
        FromName = message.FromName,
        To = message.To,
        Subject = message.Subject,
        TextBody = message.TextBody,
        IsTextStored = true,
        SafeHtml = message.SafeHtml,
        Attachments = [.. message.Attachments.Select(a => new MailThreadAttachmentResponse { Id = a.Id, FileName = a.FileName, ContentType = a.ContentType, Size = a.Size, IsInline = a.IsInline })],
        IsRead = message.IsRead,
        IsArchived = message.IsArchived,
        IsAutomatic = message.IsAutomatic,
        CanReply = message.CanReply,
        ReplyAddress = message.ReplyAddress,
        SenderVerification = message.SenderVerification,
        SenderVerificationReason = message.SenderVerificationReason,
        HasMessageIdConflict = message.HasMessageIdConflict,
        HasAiReplyDraft = message.AiReplyDraft is not null,
        AssignmentSource = message.AssignmentSource,
        CampId = message.CampId,
        CampName = message.CampName,
        ApplicationId = message.ApplicationId,
        ApplicationChildName = message.ApplicationChildName,
    };

    /// <summary>The conversation as far as the e-mail itself tells: the message and the answers sent to it.</summary>
    public static MailThreadResponse ToThread(this InboxMessageDetailResponse message)
    {
        List<MailThreadMessageResponse> messages = [.. message.Replies.Select(reply => reply.ToThreadMessage(message)).Append(message.ToThreadMessage()).OrderByDescending(m => m.At)];
        return new MailThreadResponse
        {
            Thread = new MailThreadSummaryResponse
            {
                Id = message.ThreadId,
                Subject = message.Subject,
                CounterpartyAddress = message.FromAddress,
                CounterpartyName = message.FromName,
                MessageCount = messages.Count,
                IsArchived = message.IsArchived,
                LastMessageAt = messages[0].At,
                LastMessageDirection = messages[0].Direction,
                LastMessageDeliveryStatus = messages[0].DeliveryStatus,
                CampId = message.CampId,
                CampName = message.CampName,
                ApplicationId = message.ApplicationId,
                ApplicationChildName = message.ApplicationChildName,
                ReceivedMessageIds = [message.Id],
            },
            Messages = new PaginatedResponse<MailThreadMessageResponse> { Items = messages, Page = 1, PageSize = messages.Count, TotalCount = messages.Count },
        };
    }

    private static MailThreadMessageResponse ToThreadMessage(this InboxSentReplyResponse reply, InboxMessageDetailResponse message) => new()
    {
        Id = reply.Id,
        Direction = MailDirection.Sent,
        At = reply.SentAt,
        To = reply.Recipient,
        Subject = reply.Subject,
        TextBody = reply.Body,
        IsTextStored = true,
        Attachments = [.. reply.Attachments.Select(a => new MailThreadAttachmentResponse { FileName = a.FileName, Size = a.Size })],
        AnswersMessageId = message.Id,
        DeliveryStatus = reply.DeliveryStatus,
        CampId = message.CampId,
        CampName = message.CampName,
        ApplicationId = message.ApplicationId,
        ApplicationChildName = message.ApplicationChildName,
    };

    public static MailThreadMessageResponse ToThreadMessage(this ApplicationEmailLogResponse email) => new()
    {
        Id = email.Id,
        Direction = MailDirection.Sent,
        At = email.SentAt,
        Subject = email.Subject,
        TextBody = email.BodyText,
        IsTextStored = email.IsBodyStored,
        Attachments = [.. email.AttachmentNames.Select(name => new MailThreadAttachmentResponse { FileName = name })],
        EmailType = email.EmailType,
        SentByUserName = email.SentByUserName,
        DeliveryStatus = email.DeliveryStatus,
    };
}
