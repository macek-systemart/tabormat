using System.Text.RegularExpressions;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IInboxReplyService"/>
public partial class InboxReplyService : IInboxReplyService
{
    /// <summary>Label of the e-mail in the outbox and in the history of e-mails of an application; no template stands behind it.</summary>
    public const string TemplateCode = "inbox_reply";

    public const string EmptyTextError = "Text odpovědi nesmí být prázdný.";
    public const string AutomaticMessageError = "Na automatickou zprávu se neodpovídá.";
    public const string NoReplyAddressError = "Zpráva nemá adresu, na kterou lze odpovědět.";
    public const string NotQueuedError = "Odpověď se nepodařilo zařadit k odeslání. Zkontrolujte adresu příjemce.";

    /// <summary>The identifiers of <c>References</c> kept besides the one of the e-mail answered (the newest; a long thread would grow the header for good).</summary>
    public const int MaxReferences = 10;

    public const int MaxSubjectLength = 200;

    /// <summary>The longest file name an answer keeps (the column of the attachments of answers).</summary>
    public const int MaxStoredFileNameLength = 255;

    [GeneratedRegex(@"^\s*(re|odp)\s*:", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReplyPrefix();

    private readonly IOrganizerRepository _organizers;
    private readonly IInboxRepository _inbox;
    private readonly IApplicationRepository _applications;
    private readonly IOrganizerMailIdentityService _mailIdentityService;
    private readonly IEmailSignatureService _signatures;
    private readonly IEmailQueueService _emailQueueService;
    private readonly IApplicationEmailLogRepository _applicationEmailLogRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public InboxReplyService(
        IOrganizerRepository organizers,
        IInboxRepository inbox,
        IApplicationRepository applications,
        IOrganizerMailIdentityService mailIdentityService,
        IEmailSignatureService signatures,
        IEmailQueueService emailQueueService,
        IApplicationEmailLogRepository applicationEmailLogRepository,
        IUnitOfWork unitOfWork,
        TimeProvider timeProvider)
    {
        _organizers = organizers;
        _inbox = inbox;
        _applications = applications;
        _mailIdentityService = mailIdentityService;
        _signatures = signatures;
        _emailQueueService = emailQueueService;
        _applicationEmailLogRepository = applicationEmailLogRepository;
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
    }

    public async Task<(InboxReplyResponse? Response, string? Error, int StatusCode)> ReplyAsync(
        Guid organizerId,
        Guid userId,
        bool isAdmin,
        Guid emailId,
        InboxReplyRequest request,
        List<EmailAttachment>? attachments,
        CancellationToken cancellationToken = default)
    {
        var (organizer, denied, deniedStatus) = await InboxAccess.OpenAsync(_organizers, organizerId, userId, isAdmin, cancellationToken);
        if (organizer is null)
        {
            return (null, denied, deniedStatus);
        }

        var text = request.Body.Trim();
        if (text.Length == 0)
        {
            return (null, EmptyTextError, 400);
        }

        var (target, targetError, targetStatus) = await ResolveTargetAsync(organizerId, emailId, cancellationToken);
        if (target is null)
        {
            return (null, targetError, targetStatus);
        }

        var (email, recipient, assigned, application) = target;
        var camp = assigned?.Camp ?? email.Camp;

        OrganizerMailIdentity identity;
        if (camp is not null)
        {
            camp.Organizer ??= organizer;
            identity = await _mailIdentityService.GetAsync(camp, cancellationToken);
        }
        else
        {
            identity = await _mailIdentityService.GetForOrganizerAsync(organizer, cancellationToken);
        }

        // The signature of the organizer (D-107), with the block of the event the thread is assigned to; the mailbox keeps only what the organizer wrote.
        var signature = await _signatures.RenderAsync(organizer, camp, cancellationToken);

        var subject = ReplySubject(email.Subject);
        var message = new EmailMessage
        {
            TemplateCode = TemplateCode,
            To = recipient,
            ToName = RecipientName(email, recipient),
            Subject = subject,
            Body = EmailSignatureHtml.Append(EmailHtml.TextToHtml(text.Replace("\r\n", "\n")), signature.Html, separate: true),
            ReplyTo = identity.ReplyTo,
            ReplyToName = identity.ReplyToName,
            OrganizerId = identity.OrganizerId,
            InReplyTo = email.MessageIdHeader,
            References = ThreadReferences(email),
            CorrelationId = email.Id,
            Attachments = attachments ?? []
        };

        return await _unitOfWork.ExecuteInTransactionAsync<(InboxReplyResponse? Response, string? Error, int StatusCode)>(async ct =>
        {
            if (!await _emailQueueService.PublishEmailAsync(message, ct))
            {
                return (null, NotQueuedError, 400);
            }

            // The answer is kept with the e-mail (B-282): in the transaction of the outbox row, so an answer that is queued is also shown, and one that
            // is not queued is not.
            _inbox.AddReply(ToStoredReply(email.Id, userId, recipient, subject, text, message, _timeProvider.GetUtcNow().UtcDateTime));

            // The reply is sent, so the draft an assistant wrote for this message (D-120) has done its job, whoever sent it and whatever it said.
            if (await _inbox.GetDraftAsync(email.Id, ct) is { } draft)
            {
                _inbox.RemoveDraft(draft);
            }

            await _inbox.SaveChangesAsync(ct);

            if (application is not null)
            {
                await _applicationEmailLogRepository.AddAsync(new ApplicationEmailLog
                {
                    Id = Guid.NewGuid(),
                    ApplicationId = application.Id,
                    Subject = subject,
                    BodyPreview = EmailLogPreview.Truncate(subject),
                    EmailType = ApplicationEmailType.Custom,
                    SentAt = _timeProvider.GetUtcNow().UtcDateTime,
                    SentByUserId = userId,
                    TemplateCode = TemplateCode,
                    EmailMessageId = message.MessageId
                }, ct);
                await _applicationEmailLogRepository.SaveChangesAsync(ct);
            }

            return (new InboxReplyResponse { MessageId = message.MessageId, Recipient = recipient, LoggedToApplication = application is not null }, null, 202);
        }, cancellationToken);
    }

    private sealed record ReplyTarget(InboundEmail Email, string Recipient, CampApplication? Assigned, CampApplication? Application);

    // The e-mail answered, the address the answer goes to, the application the e-mail is assigned to and (only for the family) the application the answer is tied to.
    private async Task<(ReplyTarget? Target, string? Error, int StatusCode)> ResolveTargetAsync(Guid organizerId, Guid emailId, CancellationToken cancellationToken)
    {
        var email = await _inbox.GetAsync(organizerId, emailId, cancellationToken);
        if (email is null)
        {
            return (null, InboxService.MessageNotFound, 404);
        }

        // An automatic message (an out-of-office reply, a bounce) is never answered: two such senders would answer each other for good.
        if (email.IsAutomatic)
        {
            return (null, AutomaticMessageError, 400);
        }

        var recipient = InboxReplyAddress.Resolve(email.ReplyTo, email.FromAddress);
        if (recipient is null)
        {
            return (null, NoReplyAddressError, 400);
        }

        var assigned = await FindApplicationAsync(organizerId, email, cancellationToken);

        // The Reply-To of the e-mail carries the token of the application, and every later message to that address is assigned by it. The recipient
        // is the address the sender of the message chose (its Reply-To), so a forged From of a parent with the Reply-To of a stranger would
        // hand the token to the stranger. Only the parent's account gets it (D-121: the address of a guardian is a text the parent wrote, so it would hand the token of one application to
        // any address a parent names); any other address is answered like a message without an application: from the address of the camp (or of the organizer), and the reply is not tied to the application.
        var row = assigned is null ? null : await _inbox.GetApplicationAsync(organizerId, assigned.Id, cancellationToken);
        var application = row is not null && InboxService.IsAccountAddress(row, recipient) ? assigned : null;
        return (new ReplyTarget(email, recipient, assigned, application), null, 200);
    }

    // What the mailbox keeps of an answer: the text the organizer wrote and the names and sizes of the files, never the files.
    private static InboundEmailReply ToStoredReply(
        Guid emailId, Guid userId, string recipient, string subject, string text, EmailMessage message, DateTime sentAt) => new()
    {
        Id = Guid.NewGuid(),
        InboundEmailId = emailId,
        SentAt = sentAt,
        Recipient = recipient,
        Subject = subject,
        Body = text.Replace("\r\n", "\n"),
        SentByUserId = userId,
        EmailMessageId = message.MessageId,
        DeliveryStatus = EmailDeliveryStatus.Queued,
        Attachments = message.Attachments
            .Select(a => new InboundEmailReplyAttachment { Id = Guid.NewGuid(), FileName = StoredFileName(a.FileName), Size = DecodedSize(a.Base64Content) })
            .ToList()
    };

    // A file name is the sender's text: one line, no NUL, and the length of the column.
    private static string StoredFileName(string fileName)
    {
        var name = InboundText.Truncate(InboundText.Clean(fileName, singleLine: true), MaxStoredFileNameLength);
        return name.Length == 0 ? "soubor" : name;
    }

    /// <summary>The size of the file a Base64 text stands for (the text is what <c>Convert.ToBase64String</c> made: groups of four, padded with <c>=</c>).</summary>
    public static long DecodedSize(string base64)
    {
        var padding = base64.EndsWith("==", StringComparison.Ordinal) ? 2 : base64.EndsWith('=') ? 1 : 0;
        return Math.Max(0, (long)base64.Length / 4 * 3 - padding);
    }

    // The application of the e-mail, when it still is one of this organizer (the assignment was checked when it was made; a row that is not his is ignored).
    private async Task<CampApplication?> FindApplicationAsync(Guid organizerId, InboundEmail email, CancellationToken cancellationToken)
    {
        if (email.ApplicationId is not { } applicationId)
        {
            return null;
        }

        var application = await _applications.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        return application is not null && application.Camp.OrganizerId == organizerId ? application : null;
    }

    /// <summary><c>Re: {subject}</c>; a subject that already starts like a reply (<c>Re:</c>, <c>Odp:</c>) is kept, so the prefixes do not pile up.</summary>
    public static string ReplySubject(string? subject)
    {
        // The subject is the sender's text, and a decoded header can carry a line break: it never becomes one of ours.
        var trimmed = new string((subject ?? string.Empty).Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        var result = trimmed.Length == 0 ? "Re: (bez předmětu)" : ReplyPrefix().IsMatch(trimmed) ? trimmed : $"Re: {trimmed}";
        return result.Length > MaxSubjectLength ? result[..MaxSubjectLength].TrimEnd() : result;
    }

    // The name of the sender belongs to the address he wrote from; another address of his Reply-To is shown as it is.
    private static string RecipientName(InboundEmail email, string recipient)
    {
        var name = new string(email.FromName.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return name.Length > 0 && string.Equals(recipient, email.FromAddress, StringComparison.OrdinalIgnoreCase) ? name : recipient;
    }

    /// <summary>
    /// The identifiers the reply carries in <c>References</c>: those of the e-mail answered, then its own. An e-mail whose <c>Message-ID</c>
    /// was not kept (it had none, or another message of the mailbox took the same one) has no identifier to point to, so <c>In-Reply-To</c> stays
    /// empty and only its <c>References</c> are passed on.
    /// </summary>
    public static List<string> ThreadReferences(InboundEmail email)
    {
        var ids = InboundMessageIds.ExtractAll(email.References).ToList();
        if (!string.IsNullOrEmpty(email.MessageIdHeader) && !ids.Contains(email.MessageIdHeader, StringComparer.Ordinal))
        {
            ids.Add(email.MessageIdHeader);
        }

        return ids.TakeLast(MaxReferences).ToList();
    }
}
