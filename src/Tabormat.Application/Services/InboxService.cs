using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IInboxService"/>
public class InboxService : IInboxService
{
    public const string OrganizerNotFound = InboxAccess.OrganizerNotFound;
    public const string MessageNotFound = "Zpráva nenalezena.";
    public const string AttachmentNotFound = "Příloha nenalezena.";
    public const string CampNotFound = "Tábor nenalezen.";
    public const string ApplicationOfOtherCampError = "Přihláška nepatří k vybranému táboru.";
    public const string NotSpamError = "Zprávu nelze označit jako „není spam“: zprávy označené jako spam se hned mažou.";
    public const string BulkNoMessagesError = "Vyberte alespoň jednu zprávu.";
    public const string BulkActionMissingError = "Chybí akce.";
    public static readonly string BulkTooManyError = $"Najednou lze změnit nejvýš {InboxBulkRequest.MaxIds} zpráv.";

    /// <summary>The most applications the picker of the assignment offers at once.</summary>
    public const int CandidateLimit = 20;

    private const int SuggestionLimit = 10;

    // The rows one query for the triage reads in all, whatever the number of senders: the suggestions are a hint, and a sender with more applications than this is no one.
    private const int SendersRowLimit = 200;

    // Types a browser runs or renders as a document when it gets them: a download of one is sent as plain bytes instead.
    private static readonly HashSet<string> ActiveContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "text/html", "application/xhtml+xml", "image/svg+xml", "text/xml", "application/xml", "text/javascript", "application/javascript",
        "text/css", "application/x-shockwave-flash"
    };

    private readonly IOrganizerRepository _organizers;
    private readonly IInboxRepository _inbox;
    private readonly IInboundMailRoutingRepository _routing;
    private readonly IInboxAttachmentReader _attachments;
    private readonly IFileStorageService _files;
    private readonly IInboxReplyDraftTextChecker _draftChecker;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<InboxService> _logger;

    public InboxService(
        IOrganizerRepository organizers,
        IInboxRepository inbox,
        IInboundMailRoutingRepository routing,
        IInboxAttachmentReader attachments,
        IFileStorageService files,
        IInboxReplyDraftTextChecker draftChecker,
        TimeProvider timeProvider,
        ILogger<InboxService> logger)
    {
        _organizers = organizers;
        _inbox = inbox;
        _routing = routing;
        _attachments = attachments;
        _files = files;
        _draftChecker = draftChecker;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    private DateTime UtcNow => _timeProvider.GetUtcNow().UtcDateTime;

    public async Task<(PaginatedResponse<InboxListItemResponse>? Response, string? Error, int StatusCode)> ListAsync(
        Guid organizerId, Guid userId, bool isAdmin, InboxFilter filter, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var (denied, deniedStatus) = await AuthorizeAsync(organizerId, userId, isAdmin, cancellationToken);
        if (denied is not null)
        {
            return (null, denied, deniedStatus);
        }

        (page, pageSize) = Paging.Normalize(page, pageSize);
        var (rows, total) = await _inbox.ListAsync(organizerId, filter with { Search = NullIfBlank(filter.Search) }, page, pageSize, cancellationToken);

        return (new PaginatedResponse<InboxListItemResponse>
        {
            Items = rows.Select(ToListItem).ToList(),
            Page = page,
            PageSize = pageSize,
            TotalCount = total
        }, null, 200);
    }

    public async Task<(InboxUnreadCountResponse? Response, string? Error, int StatusCode)> GetUnreadCountAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid? campId = null, CancellationToken cancellationToken = default)
    {
        var (denied, deniedStatus) = await AuthorizeAsync(organizerId, userId, isAdmin, cancellationToken);
        if (denied is not null)
        {
            return (null, denied, deniedStatus);
        }

        return (new InboxUnreadCountResponse { UnreadCount = await _inbox.CountUnreadAsync(organizerId, campId, cancellationToken) }, null, 200);
    }

    public async Task<(InboxMessageDetailResponse? Response, string? Error, int StatusCode)> GetAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid emailId, CancellationToken cancellationToken = default)
    {
        var (denied, deniedStatus) = await AuthorizeAsync(organizerId, userId, isAdmin, cancellationToken);
        if (denied is not null)
        {
            return (null, denied, deniedStatus);
        }

        var email = await _inbox.GetAsync(organizerId, emailId, cancellationToken);
        return email is null
            ? (null, MessageNotFound, 404)
            : (await BuildDetailAsync(organizerId, userId, isAdmin, email, cancellationToken), null, 200);
    }

    public async Task<(InboxMessageStateResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid emailId, UpdateInboxMessageRequest request, CancellationToken cancellationToken = default)
    {
        var (denied, deniedStatus) = await AuthorizeAsync(organizerId, userId, isAdmin, cancellationToken);
        if (denied is not null)
        {
            return (null, denied, deniedStatus);
        }

        if (request.IsSpam == false)
        {
            return (null, NotSpamError, 400);
        }

        var email = await _inbox.GetAsync(organizerId, emailId, cancellationToken);
        if (email is null)
        {
            return (null, MessageNotFound, 404);
        }

        if (request.IsSpam == true)
        {
            await DeleteEmailAsync(email, cancellationToken);
            return (new InboxMessageStateResponse { Id = emailId, Deleted = true }, null, 200);
        }

        var now = UtcNow;
        if (request.IsRead is { } read)
        {
            email.ReadAt = read ? email.ReadAt ?? now : null;
        }

        if (request.IsArchived is { } archived)
        {
            email.ArchivedAt = archived ? email.ArchivedAt ?? now : null;
        }

        await _inbox.SaveChangesAsync(cancellationToken);
        return (new InboxMessageStateResponse
        {
            Id = email.Id,
            IsRead = email.ReadAt is not null,
            IsArchived = email.ArchivedAt is not null
        }, null, 200);
    }

    public async Task<(InboxMessageDetailResponse? Response, string? Error, int StatusCode)> AssignAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid emailId, AssignInboxMessageRequest request, CancellationToken cancellationToken = default)
    {
        var (denied, deniedStatus) = await AuthorizeAsync(organizerId, userId, isAdmin, cancellationToken);
        if (denied is not null)
        {
            return (null, denied, deniedStatus);
        }

        var email = await _inbox.GetAsync(organizerId, emailId, cancellationToken);
        if (email is null)
        {
            return (null, MessageNotFound, 404);
        }

        if (request.ApplicationId is { } applicationId)
        {
            // Only a submitted application of this organizer: a foreign or a draft one is not found, whatever its identifier.
            var application = await _inbox.GetApplicationAsync(organizerId, applicationId, cancellationToken);
            if (application is null)
            {
                return (null, ResourceAccess.ApplicationNotFound, 404);
            }

            if (request.CampId is { } campId && campId != application.CampId)
            {
                return (null, ApplicationOfOtherCampError, 400);
            }

            email.ApplicationId = application.ApplicationId;
            email.CampId = application.CampId;
            email.AssignmentSource = InboundAssignmentSource.Manual;
        }
        else if (request.CampId is { } onlyCampId)
        {
            var live = await _routing.FindLiveCampIdsAsync(organizerId, [onlyCampId], cancellationToken);
            if (!live.Contains(onlyCampId))
            {
                return (null, CampNotFound, 404);
            }

            email.ApplicationId = null;
            email.CampId = onlyCampId;
            email.AssignmentSource = InboundAssignmentSource.Manual;
        }
        else
        {
            email.ApplicationId = null;
            email.CampId = null;
            email.AssignmentSource = InboundAssignmentSource.None;
        }

        await _inbox.SaveChangesAsync(cancellationToken);

        // The camp name follows the new assignment: read the e-mail again with its camp.
        var saved = await _inbox.GetAsync(organizerId, emailId, cancellationToken) ?? email;
        return (await BuildDetailAsync(organizerId, userId, isAdmin, saved, cancellationToken), null, 200);
    }

    public async Task<(List<InboxApplicationCandidateResponse>? Response, string? Error, int StatusCode)> FindApplicationCandidatesAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid emailId, string? search, CancellationToken cancellationToken = default)
    {
        var (denied, deniedStatus) = await AuthorizeAsync(organizerId, userId, isAdmin, cancellationToken);
        if (denied is not null)
        {
            return (null, denied, deniedStatus);
        }

        var email = await _inbox.GetAsync(organizerId, emailId, cancellationToken);
        if (email is null)
        {
            return (null, MessageNotFound, 404);
        }

        var term = NullIfBlank(search);
        var rows = await _inbox.FindApplicationsAsync(
            organizerId, NullIfBlank(email.FromAddress), term, email.ApplicationId, null, CandidateLimit, cancellationToken);
        return (rows.Select(row => ToCandidate(row, email.FromAddress)).ToList(), null, 200);
    }

    public async Task<(Dictionary<string, List<InboxApplicationCandidateResponse>>? Response, string? Error, int StatusCode)> FindApplicationCandidatesBySendersAsync(
        Guid organizerId, Guid userId, bool isAdmin, IReadOnlyCollection<string> senderAddresses, int perSender, CancellationToken cancellationToken = default)
    {
        var (denied, deniedStatus) = await AuthorizeAsync(organizerId, userId, isAdmin, cancellationToken);
        if (denied is not null)
        {
            return (null, denied, deniedStatus);
        }

        var senders = senderAddresses.Select(NullIfBlank).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var rows = await _inbox.FindApplicationsBySendersAsync(organizerId, senders, SendersRowLimit, cancellationToken);
        var bySender = new Dictionary<string, List<InboxApplicationCandidateResponse>>(StringComparer.OrdinalIgnoreCase);
        foreach (var sender in senders)
        {
            // The applications of the account of the sender first (D-121): an address a parent wrote as a guardian never pushes the family's own application out of the first places.
            bySender[sender] = [.. rows
                .Where(row => MatchSender(row, sender) != InboxSenderMatch.None)
                .OrderBy(row => IsAccountAddress(row, sender) ? 0 : 1)
                .Take(perSender)
                .Select(row => ToCandidate(row, sender))];
        }

        return (bySender, null, 200);
    }

    public async Task<(List<InboxApplicationCandidateResponse>? Response, string? Error, int StatusCode)> SearchApplicationsAsync(
        Guid organizerId, Guid userId, bool isAdmin, string search, Guid? campId, int limit, CancellationToken cancellationToken = default)
    {
        var (denied, deniedStatus) = await AuthorizeAsync(organizerId, userId, isAdmin, cancellationToken);
        if (denied is not null)
        {
            return (null, denied, deniedStatus);
        }

        var term = NullIfBlank(search);
        if (term is null)
        {
            return (null, "Zadejte hledaný text.", 400);
        }

        var rows = await _inbox.FindApplicationsAsync(organizerId, null, term, null, campId, Math.Clamp(limit, 1, CandidateLimit), cancellationToken);
        return (rows.Select(row => ToCandidate(row, null)).ToList(), null, 200);
    }

    public async Task<(Dictionary<Guid, string>? Response, string? Error, int StatusCode)> GetOwnTextsAsync(
        Guid organizerId, Guid userId, bool isAdmin, IReadOnlyCollection<Guid> emailIds, int length, CancellationToken cancellationToken = default)
    {
        var (denied, deniedStatus) = await AuthorizeAsync(organizerId, userId, isAdmin, cancellationToken);
        if (denied is not null)
        {
            return (null, denied, deniedStatus);
        }

        // The database hands over a head long enough to find the sender's own lines behind a quotation, and the same reading as the preview of the list picks them out.
        var heads = await _inbox.GetTextHeadsAsync(organizerId, emailIds, Math.Max(length * 4, length), cancellationToken);
        return (heads.ToDictionary(head => head.Key, head => InboundPreview.Of(head.Value, length)), null, 200);
    }

    public async Task<(InboxDownload? Download, string? Error, int StatusCode)> GetAttachmentAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid emailId, Guid attachmentId, CancellationToken cancellationToken = default)
    {
        var (denied, deniedStatus) = await AuthorizeAsync(organizerId, userId, isAdmin, cancellationToken);
        if (denied is not null)
        {
            return (null, denied, deniedStatus);
        }

        var email = await _inbox.GetAsync(organizerId, emailId, cancellationToken);
        if (email is null)
        {
            return (null, MessageNotFound, 404);
        }

        var attachment = email.Attachments.FirstOrDefault(a => a.Id == attachmentId);
        if (attachment is null)
        {
            return (null, AttachmentNotFound, 404);
        }

        var (content, error, status) = await _attachments.ReadAsync(email, attachment, cancellationToken);
        return content is null
            ? (null, error, status)
            : (new InboxDownload(content, DownloadContentType(attachment.ContentType), attachment.FileName), null, 200);
    }

    public async Task<(InboxDownload? Download, string? Error, int StatusCode)> GetSourceAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid emailId, CancellationToken cancellationToken = default)
    {
        var (denied, deniedStatus) = await AuthorizeAsync(organizerId, userId, isAdmin, cancellationToken);
        if (denied is not null)
        {
            return (null, denied, deniedStatus);
        }

        var email = await _inbox.GetAsync(organizerId, emailId, cancellationToken);
        if (email is null)
        {
            return (null, MessageNotFound, 404);
        }

        var (raw, _, status) = await _files.GetFileAsync(email.RawPath, cancellationToken);
        if (raw is null)
        {
            _logger.LogWarning("The raw file of inbound e-mail {EmailId} cannot be read (status {StatusCode})", email.Id, status);
            return (null, InboxAttachmentReader.RawMissingError, 404);
        }

        // Named by the day, not by the subject: a subject is the sender's text and has no business in a file name.
        var fileName = $"zprava-{email.ReceivedAt.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture)}.eml";
        return (new InboxDownload(raw, "message/rfc822", fileName), null, 200);
    }

    public async Task<(string? Error, int StatusCode)> DeleteAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid emailId, CancellationToken cancellationToken = default)
    {
        var (denied, deniedStatus) = await AuthorizeAsync(organizerId, userId, isAdmin, cancellationToken);
        if (denied is not null)
        {
            return (denied, deniedStatus);
        }

        var email = await _inbox.GetAsync(organizerId, emailId, cancellationToken);
        if (email is null)
        {
            return (MessageNotFound, 404);
        }

        await DeleteEmailAsync(email, cancellationToken);
        return (null, 204);
    }

    public async Task<(InboxBulkResponse? Response, string? Error, int StatusCode)> BulkAsync(
        Guid organizerId, Guid userId, bool isAdmin, InboxBulkRequest request, CancellationToken cancellationToken = default)
    {
        var (denied, deniedStatus) = await AuthorizeAsync(organizerId, userId, isAdmin, cancellationToken);
        if (denied is not null)
        {
            return (null, denied, deniedStatus);
        }

        if (request.Action is not { } action)
        {
            return (null, BulkActionMissingError, 400);
        }

        if (request.Ids.Count == 0)
        {
            return (null, BulkNoMessagesError, 400);
        }

        if (request.Ids.Count > InboxBulkRequest.MaxIds)
        {
            return (null, BulkTooManyError, 400);
        }

        // Only the e-mails of this organizer are found: an identifier of another mailbox, a deleted one or an invented one is skipped alike.
        var emails = await _inbox.GetManyAsync(organizerId, request.Ids.Distinct().ToList(), cancellationToken);
        if (emails.Count == 0)
        {
            return (new InboxBulkResponse { Affected = 0 }, null, 200);
        }

        if (action is InboxBulkAction.Delete or InboxBulkAction.Spam)
        {
            await DeleteEmailsAsync(emails, cancellationToken);
            return (new InboxBulkResponse { Affected = emails.Count }, null, 200);
        }

        var now = UtcNow;
        foreach (var email in emails)
        {
            switch (action)
            {
                case InboxBulkAction.Read:
                    email.ReadAt ??= now;
                    break;
                case InboxBulkAction.Unread:
                    email.ReadAt = null;
                    break;
                case InboxBulkAction.Archive:
                    email.ArchivedAt ??= now;
                    break;
                case InboxBulkAction.Unarchive:
                    email.ArchivedAt = null;
                    break;
            }
        }

        await _inbox.SaveChangesAsync(cancellationToken);
        return (new InboxBulkResponse { Affected = emails.Count }, null, 200);
    }

    public async Task<(InboxBulkResponse? Response, string? Error, int StatusCode)> MarkAllReadAsync(
        Guid organizerId, Guid userId, bool isAdmin, InboxMarkAllReadRequest request, CancellationToken cancellationToken = default)
    {
        var (denied, deniedStatus) = await AuthorizeAsync(organizerId, userId, isAdmin, cancellationToken);
        if (denied is not null)
        {
            return (null, denied, deniedStatus);
        }

        // The same selection as the list with the same filters (the unread filter is implied), not only the page the organizer sees.
        var filter = new InboxFilter(request.CampId, request.ApplicationId, request.Unassigned, true, request.Archived, NullIfBlank(request.Search));
        var marked = await _inbox.MarkAllReadAsync(organizerId, filter, UtcNow, cancellationToken);
        return (new InboxBulkResponse { Affected = marked }, null, 200);
    }

    public async Task<(IReadOnlyList<Guid>? Response, string? Error, int StatusCode)> GetOwnedIdsAsync(
        Guid organizerId, Guid userId, bool isAdmin, IReadOnlyCollection<Guid> emailIds, CancellationToken cancellationToken = default)
    {
        var (denied, deniedStatus) = await AuthorizeAsync(organizerId, userId, isAdmin, cancellationToken);
        if (denied is not null)
        {
            return (null, denied, deniedStatus);
        }

        var emails = await _inbox.GetManyAsync(organizerId, emailIds, cancellationToken);
        return ([.. emails.Select(e => e.Id)], null, 200);
    }

    // The row first, the file after: a failure between the two leaves an orphan file (the retention cleans it), never a row without a file. The rows of
    // all the e-mails go in one save (a bulk delete), the files after it; the answers sent to an e-mail go with it (cascade from the queue row).
    private Task DeleteEmailAsync(InboundEmail email, CancellationToken cancellationToken) => DeleteEmailsAsync([email], cancellationToken);

    private async Task DeleteEmailsAsync(IReadOnlyCollection<InboundEmail> emails, CancellationToken cancellationToken)
    {
        var files = emails.Select(email => (email.Id, email.RawPath, MessageId: email.InboundMessageId)).ToList();

        // What the organizer wrote in the answers is mail of the deleted conversation too: the history of the application keeps that they were sent, not their text.
        foreach (var log in await _inbox.GetHistoryOfRepliesAsync([.. emails.Select(email => email.Id)], cancellationToken))
        {
            log.BodyText = null;
        }

        foreach (var email in emails)
        {
            _inbox.Remove(email);
        }

        await _inbox.SaveChangesAsync(cancellationToken);

        foreach (var (emailId, rawPath, messageId) in files)
        {
            if (string.IsNullOrEmpty(rawPath) || await _inbox.RawPathInUseAsync(rawPath, messageId, cancellationToken))
            {
                continue;
            }

            try
            {
                if (!await _files.DeleteFileAsync(rawPath, cancellationToken))
                {
                    _logger.LogWarning("The raw file of deleted inbound e-mail {EmailId} was not deleted; the retention removes it", emailId);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "The raw file of deleted inbound e-mail {EmailId} could not be deleted; the retention removes it", emailId);
            }
        }
    }

    // The mailbox is the owner's alone: an admin is refused here, before anything of it is read (D-098).
    private Task<(string? Error, int StatusCode)> AuthorizeAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken) =>
        InboxAccess.AuthorizeAsync(_organizers, organizerId, userId, isAdmin, cancellationToken);

    private async Task<InboxMessageDetailResponse> BuildDetailAsync(Guid organizerId, Guid userId, bool isAdmin, InboundEmail email, CancellationToken cancellationToken)
    {
        var rows = await _inbox.FindApplicationsAsync(
            organizerId, NullIfBlank(email.FromAddress), null, email.ApplicationId, null, SuggestionLimit, cancellationToken);
        var suggestions = rows.Select(row => ToCandidate(row, email.FromAddress)).ToList();
        var assigned = rows.FirstOrDefault(row => row.ApplicationId == email.ApplicationId);
        var replyAddress = InboxReplyAddress.Resolve(email.ReplyTo, email.FromAddress);
        var replies = await _inbox.GetRepliesAsync(email.Id, cancellationToken);
        var draft = await _inbox.GetDraftAsync(email.Id, cancellationToken);

        return new InboxMessageDetailResponse
        {
            Id = email.Id,
            ThreadId = email.ThreadKey,
            FromAddress = email.FromAddress,
            FromName = email.FromName,
            To = email.To,
            Cc = email.Cc,
            ReplyAddress = replyAddress,
            Subject = email.Subject,
            ReceivedAt = email.ReceivedAt,
            SentDate = email.SentDate,
            IsRead = email.ReadAt is not null,
            IsArchived = email.ArchivedAt is not null,
            IsAutomatic = email.IsAutomatic,
            CanReply = !email.IsAutomatic && replyAddress is not null,
            TextBody = email.TextBody,
            SafeHtml = SafeHtmlOf(email),
            Attachments = email.Attachments
                .OrderBy(a => a.PartIndex)
                .Select(a => new InboxAttachmentResponse
                {
                    Id = a.Id,
                    FileName = a.FileName,
                    ContentType = a.ContentType,
                    Size = a.Size,
                    IsInline = a.IsInline
                })
                .ToList(),
            Replies = replies.Select(ToSentReply).ToList(),
            SenderVerification = email.SenderVerification,
            SenderVerificationReason = ReadVerificationReason(email.SenderVerificationDetail),
            HasMessageIdConflict = email.InboundMessage?.LastError == InboundMailFailure.MessageIdConflict,
            AssignmentSource = email.AssignmentSource,
            CampId = email.CampId,
            CampName = email.Camp?.Name,
            ApplicationId = email.ApplicationId,
            ApplicationChildName = assigned?.ChildName,
            Suggestions = suggestions,
            AiReplyDraft = draft is null ? null : await ToDraftResponseAsync(organizerId, userId, isAdmin, email, draft, replyAddress, assigned, cancellationToken)
        };
    }

    /// <summary>
    /// The draft with what the organizer has to check before he sends it (D-120): the text against the guard of the texts of an assistant, the address the reply goes to, the check of the sender
    /// and whether the address is the e-mail of the parent's account of the application the message is assigned to (D-121).
    /// </summary>
    private async Task<InboxReplyDraftResponse> ToDraftResponseAsync(
        Guid organizerId, Guid userId, bool isAdmin, InboundEmail email, InboxReplyDraft draft, string? replyAddress, InboxApplicationRow? assigned, CancellationToken cancellationToken)
    {
        var response = InboxReplyDraftService.ToResponse(draft);
        var warnings = (await _draftChecker.CheckAsync(organizerId, userId, isAdmin, draft.Body, cancellationToken)).ToList();
        if (replyAddress is not null && !string.Equals(replyAddress.Trim(), email.FromAddress.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            warnings.Add(InboxReplyDraftWarning.ReplyAddressDiffers);
        }

        if (email.SenderVerification != SenderVerificationStatus.Verified)
        {
            warnings.Add(InboxReplyDraftWarning.SenderNotVerified);
        }

        // Where the answer goes is the one thing a hostile message can steer by its own address: it is not the e-mail of the parent's account, or there is no family to compare it with. The address
        // of a guardian does not switch the warning off: the parent wrote it and nobody checked it (D-121).
        if (replyAddress is not null && (assigned is null || !IsAccountAddress(assigned, replyAddress)))
        {
            warnings.Add(InboxReplyDraftWarning.RecipientNotGuardian);
        }

        response.Warnings = [.. warnings.Distinct().Order()];
        return response;
    }

    // The HTML body for the sandboxed frame, null when there is none or nothing of it is left.
    internal static string? SafeHtmlOf(InboundEmail email) =>
        string.IsNullOrWhiteSpace(email.HtmlBody) ? null : NullIfBlank(EmailHtml.SanitizeInbound(email.HtmlBody));

    private static InboxListItemResponse ToListItem(InboxListRow row) => new()
    {
        Id = row.Id,
        ThreadId = row.ThreadId,
        FromAddress = row.FromAddress,
        FromName = row.FromName,
        Subject = row.Subject,
        Preview = row.Preview,
        ReceivedAt = row.ReceivedAt,
        IsRead = row.ReadAt is not null,
        IsArchived = row.ArchivedAt is not null,
        IsReplied = row.IsReplied,
        IsAutomatic = row.IsAutomatic,
        AttachmentCount = row.AttachmentCount,
        CampId = row.CampId,
        CampName = row.CampName,
        ApplicationId = row.ApplicationId,
        ApplicationChildName = row.ApplicationChildName,
        AssignmentSource = row.AssignmentSource,
        SenderVerification = row.SenderVerification
    };

    private static InboxSentReplyResponse ToSentReply(InboundEmailReply reply) => new()
    {
        Id = reply.Id,
        SentAt = reply.SentAt,
        Recipient = reply.Recipient,
        Subject = reply.Subject,
        Body = reply.Body,
        Attachments = reply.Attachments
            .OrderBy(a => a.FileName, StringComparer.Ordinal)
            .Select(a => new InboxSentReplyAttachmentResponse { FileName = a.FileName, Size = a.Size })
            .ToList(),
        DeliveryStatus = reply.DeliveryStatus
    };

    /// <summary>The application as a candidate of the assignment, with how the sender of the e-mail relates to it.</summary>
    public static InboxApplicationCandidateResponse ToCandidate(InboxApplicationRow row, string? senderAddress) => new()
    {
        ApplicationId = row.ApplicationId,
        CampId = row.CampId,
        CampName = row.CampName,
        ChildName = row.ChildName,
        Status = row.Status,
        SenderMatch = MatchSender(row, senderAddress)
    };

    /// <summary>
    /// The address of the sender is the e-mail of the parent's account of the application, without regard to case and to the spaces around it (D-121). It is the one address of a family that nobody
    /// writes freely: the registration confirmed it with a code (D-059, an account whose e-mail nobody confirmed does not sign in and so owns no application), and the e-mail of the primary
    /// guardian is checked against it on every write path (<c>GuardianService</c>), so it is no second source. The address of a guardian is a text the parent wrote and nobody verified (the second
    /// guardian's address is free, the parent can write there the address of anybody), so it is no proof of who the sender is.
    /// </summary>
    public static bool IsAccountAddress(InboxApplicationRow row, string? senderAddress) =>
        senderAddress?.Trim() is { Length: > 0 } sender && Same(row.ParentEmail, sender);

    /// <summary>
    /// The verified sender of the family (D-121): the message passed the check of its domain (<see cref="SenderVerificationStatus.Verified"/>) and its real address (<c>From</c>) is the e-mail of the parent's
    /// account of the application. The one rule of everything an assistant does with a message without a person: saving an attachment among the documents and files of the family. The check
    /// vouches for the domain of the address, not for its mailbox (a sender who may sign for the domain, the school or the family's own, passes it with any address of it), which is why
    /// what an assistant saves is bound by the other limits too (a document is never approved, the family sees what a person put there).
    /// </summary>
    public static bool IsVerifiedFamilySender(InboxApplicationRow row, string? senderAddress, SenderVerificationStatus verification) =>
        verification == SenderVerificationStatus.Verified && IsAccountAddress(row, senderAddress);

    /// <summary>
    /// How the address of the sender stands to the contacts of the application: the same address without regard to case. Only a hint for the organizer (a sender can be forged, the verification says
    /// more): <see cref="InboxSenderMatch.Parent"/> is the account e-mail, <see cref="IsAccountAddress"/>; a guardian's address is a text the parent wrote, so it gives a suggestion of an application
    /// but no trust (D-121), and it decides nothing an assistant or a warning relies on.
    /// </summary>
    public static InboxSenderMatch MatchSender(InboxApplicationRow row, string? senderAddress)
    {
        var sender = senderAddress?.Trim();
        if (string.IsNullOrEmpty(sender))
        {
            return InboxSenderMatch.None;
        }

        if (Same(row.ParentEmail, sender))
        {
            return InboxSenderMatch.Parent;
        }

        if (Same(row.PrimaryGuardianEmail, sender))
        {
            return InboxSenderMatch.PrimaryGuardian;
        }

        return Same(row.SecondaryGuardianEmail, sender) ? InboxSenderMatch.SecondaryGuardian : InboxSenderMatch.None;
    }

    private static bool Same(string? address, string sender) =>
        !string.IsNullOrWhiteSpace(address) && string.Equals(address.Trim(), sender, StringComparison.OrdinalIgnoreCase);

    private static string DownloadContentType(string declared)
    {
        var type = declared.Trim();
        var slash = type.IndexOf('/');
        var plain = slash > 0 && slash < type.Length - 1 && type.All(c => char.IsAsciiLetterOrDigit(c) || c is '/' or '.' or '-' or '+' or '_');
        return plain && !ActiveContentTypes.Contains(type) && !type.EndsWith("+xml", StringComparison.OrdinalIgnoreCase)
            ? type
            : "application/octet-stream";
    }

    // The detail of the verification is the JSON of SenderVerificationResult; the sentence for the organizer is its Reason.
    internal static string? ReadVerificationReason(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(detail);
            return document.RootElement.ValueKind == JsonValueKind.Object
                   && document.RootElement.TryGetProperty("Reason", out var reason)
                   && reason.ValueKind == JsonValueKind.String
                ? NullIfBlank(reason.GetString())
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
