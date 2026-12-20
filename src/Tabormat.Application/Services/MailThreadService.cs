using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IMailThreadService"/>
public class MailThreadService : IMailThreadService
{
    public const string ThreadNotFound = "Vlákno nenalezeno.";
    public const string MessageNotFound = "Zpráva ve vlákně nenalezena.";

    /// <summary>The most related threads a thread shows.</summary>
    public const int RelatedLimit = 5;

    // The newest messages of the counterparty whose subjects are compared; a conversation older than these is no hint.
    private const int RelatedCandidates = 50;

    private readonly IOrganizerRepository _organizers;
    private readonly IApplicationRepository _applications;
    private readonly IMailThreadRepository _threads;

    public MailThreadService(IOrganizerRepository organizers, IApplicationRepository applications, IMailThreadRepository threads)
    {
        _organizers = organizers;
        _applications = applications;
        _threads = threads;
    }

    public async Task<(PaginatedResponse<MailThreadSummaryResponse>? Response, string? Error, int StatusCode)> ListInboxThreadsAsync(
        Guid organizerId, Guid userId, bool isAdmin, InboxFilter filter, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var (denied, deniedStatus) = await InboxAccess.AuthorizeAsync(_organizers, organizerId, userId, isAdmin, cancellationToken);
        return denied is not null
            ? (null, denied, deniedStatus)
            : (await ListAsync(new MailThreadScope(organizerId), filter, page, pageSize, cancellationToken), null, 200);
    }

    public async Task<(MailThreadResponse? Response, string? Error, int StatusCode)> GetInboxThreadAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid threadId, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var (denied, deniedStatus) = await InboxAccess.AuthorizeAsync(_organizers, organizerId, userId, isAdmin, cancellationToken);
        return denied is not null
            ? (null, denied, deniedStatus)
            : await GetAsync(new MailThreadScope(organizerId), threadId, page, pageSize, cancellationToken);
    }

    public async Task<(MailThreadResponse? Response, string? Error, int StatusCode)> GetInboxThreadMessageAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid threadId, Guid messageId, CancellationToken cancellationToken = default)
    {
        var (denied, deniedStatus) = await InboxAccess.AuthorizeAsync(_organizers, organizerId, userId, isAdmin, cancellationToken);
        return denied is not null
            ? (null, denied, deniedStatus)
            : await GetAsync(new MailThreadScope(organizerId), threadId, 1, 1, cancellationToken, messageId);
    }

    public async Task<(PaginatedResponse<MailThreadSummaryResponse>? Response, string? Error, int StatusCode)> ListApplicationThreadsAsync(
        Guid applicationId, Guid userId, bool isAdmin, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var (scope, error, status) = await OpenApplicationAsync(applicationId, userId, isAdmin, cancellationToken);
        return scope is null ? (null, error, status) : (await ListAsync(scope, null, page, pageSize, cancellationToken), null, 200);
    }

    public async Task<(MailThreadResponse? Response, string? Error, int StatusCode)> GetApplicationThreadAsync(
        Guid applicationId, Guid userId, bool isAdmin, Guid threadId, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var (scope, error, status) = await OpenApplicationAsync(applicationId, userId, isAdmin, cancellationToken);
        return scope is null ? (null, error, status) : await GetAsync(scope, threadId, page, pageSize, cancellationToken);
    }

    // The e-mails sent about an application are part of it and the admin reads them; the answers of the parent are mail of the organizer and he does not. The two are together here, so he gets neither.
    private async Task<(MailThreadScope? Scope, string? Error, int StatusCode)> OpenApplicationAsync(
        Guid applicationId, Guid userId, bool isAdmin, CancellationToken cancellationToken)
    {
        var application = await _applications.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, ResourceAccess.ApplicationNotFound, 404);
        }

        var caller = new Caller(userId, isAdmin);
        var mailbox = ResourceAccess.ForOrganizerMailbox(application.Camp.Organizer, caller);
        if (mailbox.IsDenied)
        {
            return (null, mailbox.Error, mailbox.StatusCode);
        }

        var access = ResourceAccess.ForApplicationAsOrganizer(application, caller, AccessIntent.Read, ResourceAccess.AccessDenied);
        return access.IsDenied ? (null, access.Error, access.StatusCode) : (new MailThreadScope(application.Camp.OrganizerId, applicationId), null, 200);
    }

    private async Task<PaginatedResponse<MailThreadSummaryResponse>> ListAsync(
        MailThreadScope scope, InboxFilter? filter, int page, int pageSize, CancellationToken cancellationToken)
    {
        (page, pageSize) = Paging.Normalize(page, pageSize);
        var (ids, total) = await _threads.ListAsync(scope, filter, page, pageSize, cancellationToken);
        return new PaginatedResponse<MailThreadSummaryResponse>
        {
            Items = await SummariesAsync(scope, ids, filter?.Archived == true, cancellationToken),
            Page = page,
            PageSize = pageSize,
            TotalCount = total
        };
    }

    // In the order of the identifiers.
    private async Task<List<MailThreadSummaryResponse>> SummariesAsync(MailThreadScope scope, IReadOnlyList<Guid> ids, bool archive, CancellationToken cancellationToken)
    {
        var rows = (await _threads.GetRowsAsync(scope, ids, cancellationToken)).ToLookup(row => row.ThreadId);

        // A thread deleted between the two queries has no messages any more.
        return [.. ids.Where(rows.Contains).Select(id => ToSummary(id, [.. rows[id]], archive))];
    }

    private async Task<(MailThreadResponse? Response, string? Error, int StatusCode)> GetAsync(
        MailThreadScope scope, Guid threadId, int page, int pageSize, CancellationToken cancellationToken, Guid? onlyMessageId = null)
    {
        (page, pageSize) = Paging.Normalize(page, pageSize);
        var rows = await _threads.GetRowsAsync(scope, [threadId], cancellationToken);
        if (rows.Count == 0)
        {
            return (null, ThreadNotFound, 404);
        }

        // The history of an application names the message by its own line; here it is one message with the answer, or with the lines of the other applications.
        var listed = onlyMessageId is not { } wanted ? rows : [.. rows.Where(row => row.Id == wanted || row.HistoryIds.Contains(wanted))];
        if (listed.Count == 0)
        {
            return (null, MessageNotFound, 404);
        }

        var summary = ToSummary(threadId, rows, archive: false);
        return (new MailThreadResponse
        {
            Thread = summary,
            Messages = new PaginatedResponse<MailThreadMessageResponse>
            {
                Items = await MessagesAsync(scope.OrganizerId, [.. listed.Skip((page - 1) * pageSize).Take(pageSize)], rows, cancellationToken),
                Page = page,
                PageSize = pageSize,
                TotalCount = listed.Count
            },
            Related = scope.ApplicationId is null && rows.All(row => row.ContactFingerprint is null)
                ? await RelatedAsync(scope, summary, cancellationToken) : []
        }, null, 200);
    }

    private static MailThreadSummaryResponse ToSummary(Guid threadId, IReadOnlyList<MailThreadRow> rows, bool archive)
    {
        var last = rows[0];
        var received = rows.Where(row => row.Source == MailThreadMessageSource.Received).ToList();
        var counterparty = received.FirstOrDefault() ?? last;
        var place = rows.FirstOrDefault(row => row.ApplicationId is not null) ?? rows.FirstOrDefault(row => row.CampId is not null);
        return new MailThreadSummaryResponse
        {
            Id = threadId,
            Subject = rows[^1].Subject,
            CounterpartyAddress = counterparty.Address,
            CounterpartyName = counterparty.Name,
            MessageCount = rows.Count,
            UnreadCount = received.Count(row => !row.IsRead && row.IsArchived == archive),
            UnassignedCount = received.Count(row => row.ApplicationId is null && row.CampId is null),
            IsArchived = received.Count > 0 && received.All(row => row.IsArchived),
            IsAutomatic = received.FirstOrDefault()?.IsAutomatic == true,
            LastMessageAt = last.At,
            LastMessageDirection = DirectionOf(last),
            LastMessageDeliveryStatus = last.DeliveryStatus,
            LastMessagePreview = last.Source == MailThreadMessageSource.Received ? last.Text : InboundPreview.Of(last.Text),
            HasAttachments = rows.Any(row => row.HasAttachments),
            SenderVerification = received.FirstOrDefault()?.SenderVerification,
            CampId = place?.CampId,
            CampName = place?.CampName,
            ApplicationId = place?.ApplicationId,
            ApplicationChildName = place?.ApplicationChildName,
            ReceivedMessageIds = [.. received.Select(row => row.Id)]
        };
    }

    private static MailDirection DirectionOf(MailThreadRow row) => row.Source == MailThreadMessageSource.Received ? MailDirection.Received : MailDirection.Sent;

    private async Task<List<MailThreadMessageResponse>> MessagesAsync(
        Guid organizerId, List<MailThreadRow> page, IReadOnlyList<MailThreadRow> thread, CancellationToken cancellationToken)
    {
        List<Guid> IdsOf(MailThreadMessageSource source) => [.. page.Where(row => row.Source == source).Select(row => row.Id)];

        var received = (await _threads.GetReceivedAsync(organizerId, IdsOf(MailThreadMessageSource.Received), cancellationToken)).ToDictionary(e => e.Id);
        var answers = (await _threads.GetAnswersAsync(organizerId, IdsOf(MailThreadMessageSource.Answer), cancellationToken)).ToDictionary(r => r.Id);
        var history = (await _threads.GetHistoryAsync(organizerId, IdsOf(MailThreadMessageSource.History), cancellationToken)).ToDictionary(l => l.Id);
        var places = thread.Where(row => row.Source == MailThreadMessageSource.Received).ToDictionary(row => row.Id);
        var known = KnownAddresses(thread);
        var contacts = thread.Where(r => r.ContactFingerprint is not null && r.EmailMessageId.HasValue).ToList();
        bool IsKnown(string address) => known.Contains(AccountEmail.Normalize(address))
            || contacts.Any(r => r.ContactFingerprint == SentEmailLog.Fingerprint(r.EmailMessageId!.Value, address));

        var messages = new List<MailThreadMessageResponse>(page.Count);
        foreach (var row in page)
        {
            // A message deleted since the rows were read is simply not there any more.
            var message = row.Source switch
            {
                MailThreadMessageSource.Received => received.TryGetValue(row.Id, out var email) ? ToMessage(row, email, IsKnown) : null,
                MailThreadMessageSource.Answer => answers.TryGetValue(row.Id, out var reply) ? ToMessage(row, reply, places.GetValueOrDefault(reply.InboundEmailId)) : null,
                _ => history.TryGetValue(row.Id, out var log) ? ToMessage(row, log) : null
            };
            if (message is not null)
            {
                messages.Add(message);
            }
        }

        return messages;
    }

    // Whom the conversation is with: those something was sent to, and the one who began it.
    private static HashSet<string> KnownAddresses(IReadOnlyList<MailThreadRow> thread) =>
    [
        .. thread.Where(row => row.Source != MailThreadMessageSource.Received)
            .Select(row => row.Address)
            .Append(thread[^1].Address)
            .Append(InboxReplyAddress.Resolve(thread[^1].ReplyTo, thread[^1].Address) ?? string.Empty)
            .Select(AccountEmail.Normalize)
    ];

    private static MailThreadMessageResponse ToMessage(MailThreadRow row, InboundEmail email, Func<string, bool> isKnown)
    {
        var replyAddress = InboxReplyAddress.Resolve(email.ReplyTo, email.FromAddress);
        return Placed(row, new MailThreadMessageResponse
        {
            Id = email.Id,
            Direction = MailDirection.Received,
            At = email.ReceivedAt,
            FromAddress = email.FromAddress,
            FromName = email.FromName,
            To = email.To,
            Subject = email.Subject,
            TextBody = email.TextBody,
            IsTextStored = true,
            SafeHtml = InboxService.SafeHtmlOf(email),
            Attachments = [.. email.Attachments.OrderBy(a => a.PartIndex).Select(a => new MailThreadAttachmentResponse
            {
                Id = a.Id,
                FileName = a.FileName,
                ContentType = a.ContentType,
                Size = a.Size,
                IsInline = a.IsInline
            })],
            IsRead = email.ReadAt is not null,
            IsArchived = email.ArchivedAt is not null,
            IsAutomatic = email.IsAutomatic,
            CanReply = !email.IsAutomatic && replyAddress is not null,
            ReplyAddress = replyAddress,
            IsNewAddress = replyAddress is not null && !isKnown(replyAddress),
            SenderVerification = email.SenderVerification,
            SenderVerificationReason = InboxService.ReadVerificationReason(email.SenderVerificationDetail),
            HasMessageIdConflict = email.InboundMessage?.LastError == InboundMailFailure.MessageIdConflict,
            HasAiReplyDraft = email.ReplyDraft is not null,
            AssignmentSource = email.AssignmentSource
        });
    }

    private static MailThreadMessageResponse ToMessage(MailThreadRow row, InboundEmailReply reply, MailThreadRow? answered) => Placed(answered ?? row, new MailThreadMessageResponse
    {
        Id = reply.Id,
        Direction = MailDirection.Sent,
        At = reply.SentAt,
        To = reply.Recipient,
        Subject = reply.Subject,
        TextBody = reply.Body,
        IsTextStored = true,
        Attachments = [.. reply.Attachments.OrderBy(a => a.FileName, StringComparer.Ordinal).Select(a => new MailThreadAttachmentResponse { FileName = a.FileName, Size = a.Size })],
        AnswersMessageId = reply.InboundEmailId,
        SentByUserName = reply.SentByUser?.Email,
        DeliveryStatus = reply.DeliveryStatus
    });

    private static MailThreadMessageResponse ToMessage(MailThreadRow row, ApplicationEmailLog log) => Placed(row, new MailThreadMessageResponse
    {
        Id = log.Id,
        Direction = MailDirection.Sent,
        At = log.SentAt,
        To = log.MailTarget switch
        {
            ParentMailTarget.Contact => "Kontaktní e-mail rodiče",
            ParentMailTarget.AccountCopy => "Kopie na přihlašovací e-mail rodiče",
            _ => row.Address
        },
        Subject = log.Subject,
        TextBody = log.BodyText,
        IsTextStored = log.BodyText is not null,
        Attachments = [.. SentEmailLog.AttachmentNamesOf(log).Select(name => new MailThreadAttachmentResponse { FileName = name })],
        EmailType = log.EmailType,
        SentByUserName = log.SentByUser?.Email,
        DeliveryStatus = log.DeliveryStatus
    });

    private static MailThreadMessageResponse Placed(MailThreadRow row, MailThreadMessageResponse message)
    {
        message.CampId = row.CampId;
        message.CampName = row.CampName;
        message.ApplicationId = row.ApplicationId;
        message.ApplicationChildName = row.ApplicationChildName;
        return message;
    }

    // Only a hint for the eye: a client that leaves In-Reply-To and References out starts a new thread, and nothing but the subject tells that it goes on.
    private async Task<List<MailThreadSummaryResponse>> RelatedAsync(MailThreadScope scope, MailThreadSummaryResponse thread, CancellationToken cancellationToken)
    {
        var subject = MailSubject.Comparable(thread.Subject);
        if (subject.Length == 0)
        {
            return [];
        }

        var candidates = await _threads.FindByCounterpartyAsync(scope.OrganizerId, thread.CounterpartyAddress, thread.Id, RelatedCandidates, cancellationToken);
        var ids = candidates.Where(candidate => MailSubject.Comparable(candidate.Subject) == subject).Select(candidate => candidate.ThreadId).Distinct().Take(RelatedLimit).ToList();
        return ids.Count == 0 ? [] : await SummariesAsync(scope, ids, archive: false, cancellationToken);
    }
}
