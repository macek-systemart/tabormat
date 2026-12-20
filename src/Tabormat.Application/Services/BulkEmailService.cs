using Tabormat.Shared.DTOs;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Services;

/// <summary>
/// Hromadný e-mail pořadatele rodičům účastníků tábora (šablona <c>bulk_email</c>, přílohy, záznam do historie
/// e-mailů přihlášek a <see cref="EmailSendLog"/>). Proměnné textu (<see cref="ReplyVariables"/>, D-125) se vyplní pro každého příjemce zvlášť.
/// Urgence chybějících dokumentů (D-142, <c>BulkEmailService.MissingDocuments.cs</c>) používá stejné řazení do fronty a stejné proměnné, jen s pevnou šablonou a příjemci, které určí server.
/// </summary>
public partial class BulkEmailService : IBulkEmailService
{
    private readonly TeamAccess? _team;
    private readonly IApplicationRepository _applicationRepository;
    private readonly ICampRepository _campRepository;
    private readonly IInvoiceRepository _invoiceRepository;
    private readonly IEmailTemplateRenderer _emailTemplateRenderer;
    private readonly IEmailQueueService _emailQueueService;
    private readonly IApplicationEmailLogRepository _applicationEmailLogRepository;
    private readonly IEmailSendLogRepository _emailSendLogRepository;
    private readonly IOrganizerMailIdentityService _mailIdentityService;
    private readonly IApplicationReadinessService _readiness;
    private readonly IChildInfoRepository _childInfoRepository;
    private readonly IPrimaryGuardianRepository _primaryGuardianRepository;
    private readonly ICampRequiredDocumentRepository _requiredDocumentRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public BulkEmailService(
        IApplicationRepository applicationRepository,
        ICampRepository campRepository,
        IInvoiceRepository invoiceRepository,
        IEmailTemplateRenderer emailTemplateRenderer,
        IEmailQueueService emailQueueService,
        IApplicationEmailLogRepository applicationEmailLogRepository,
        IEmailSendLogRepository emailSendLogRepository,
        IOrganizerMailIdentityService mailIdentityService,
        IApplicationReadinessService readiness,
        IChildInfoRepository childInfoRepository,
        IPrimaryGuardianRepository primaryGuardianRepository,
        ICampRequiredDocumentRepository requiredDocumentRepository,
        IUnitOfWork unitOfWork,
        TimeProvider timeProvider,
        TeamAccess? team = null)
    {
        _team = team;
        _applicationRepository = applicationRepository;
        _campRepository = campRepository;
        _invoiceRepository = invoiceRepository;
        _emailTemplateRenderer = emailTemplateRenderer;
        _emailQueueService = emailQueueService;
        _applicationEmailLogRepository = applicationEmailLogRepository;
        _emailSendLogRepository = emailSendLogRepository;
        _mailIdentityService = mailIdentityService;
        _readiness = readiness;
        _childInfoRepository = childInfoRepository;
        _primaryGuardianRepository = primaryGuardianRepository;
        _requiredDocumentRepository = requiredDocumentRepository;
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
    }

    // D-023: the business change and the e-mails it queues in the outbox (same DbContext) are committed in one
    // transaction - a failure in between leaves neither.
    public Task<(BulkEmailResponse? Response, string? Error, int StatusCode)> BulkSendEmailAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        BulkEmailRequest request,
        List<EmailAttachment>? attachments = null,
        CancellationToken cancellationToken = default) =>
        _unitOfWork.ExecuteInTransactionAsync(ct => BulkSendEmailCoreAsync(campId, userId, isAdmin, request, attachments, ct), cancellationToken);

    private async Task<(BulkEmailResponse? Response, string? Error, int StatusCode)> BulkSendEmailCoreAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        BulkEmailRequest request,
        List<EmailAttachment>? attachments = null,
        CancellationToken cancellationToken = default)
    {
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        var access = ResourceAccess.ForCampWork(camp, new Caller(userId, isAdmin, _team), AccessIntent.Write);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var usesMissingItems = UsesMissingItems(request.Subject) || UsesMissingItems(request.Body);
        if (_team?.Role is not null && (request.IsPaidFilter.HasValue || usesMissingItems))
            return (null, ResourceAccess.AccessDenied, 403);

        List<CampApplication> recipients;

        if (request.ApplicationIds is not null && request.ApplicationIds.Count > 0)
        {
            // Use explicit ApplicationIds
            recipients = await _applicationRepository.GetByIdsAndCampIdAsync(
                request.ApplicationIds, campId, cancellationToken);
        }
        else
        {
            // Use filters to find recipients
            ApplicationStatus? statusFilter = null;
            if (!string.IsNullOrWhiteSpace(request.StatusFilter))
            {
                if (!Enum.TryParse<ApplicationStatus>(request.StatusFilter, true, out var parsedStatus))
                {
                    return (null, "Neplatná hodnota filtru stavu.", 400);
                }
                statusFilter = parsedStatus;
            }

            recipients = await _applicationRepository.GetAllByCampIdAsync(
                campId, statusFilter, null, null, "createdAt", cancellationToken);

            // Bez výslovného filtru stavu nechodí hromadný e-mail na zrušené a zamítnuté přihlášky ani na náhradníky (nemají místo, D-128);
            // pořadatel jim píše výslovným filtrem „Náhradník“ nebo výběrem přihlášek.
            if (statusFilter is null)
            {
                recipients = recipients
                    .Where(a => a.Status is not (ApplicationStatus.Cancelled or ApplicationStatus.Rejected or ApplicationStatus.Waitlisted))
                    .ToList();
            }
        }

        // Apply isPaidFilter if set
        if (request.IsPaidFilter.HasValue)
        {
            var paidByApplicationId = await ParticipantLookups.LoadPaymentStatusAsync(_invoiceRepository, recipients.Select(a => a.Id).ToList(), cancellationToken);
            recipients = recipients
                .Where(a => request.IsPaidFilter.Value == (paidByApplicationId[a.Id] == true))
                .ToList();
        }

        if (recipients.Count == 0)
        {
            return (null, "Nebyli nalezeni žádní příjemci.", 400);
        }

        // Renders the text into the template of the event (graceful degradation: without it the text goes out as it is, with the signature), always escaping HTML and turning
        // newlines into <br> first. The variables are filled in before, so what a parent wrote into a name is escaped like the rest of the text.
        async Task<(string Subject, string Body)> RenderMessageAsync(string subject, string text)
        {
            var bodyForTemplate = EmailHtml.TextToHtml(text);
            var bulkVariables = new Dictionary<string, string>
            {
                ["subject"] = subject,
                ["body"] = bodyForTemplate,
                ["campName"] = camp.Name,
                ["organizerName"] = camp.Organizer?.OrganizationName ?? string.Empty,
                ["organizerEmail"] = camp.Organizer?.ContactEmail ?? string.Empty,
                ["organizerPhone"] = camp.Organizer?.ContactPhone ?? string.Empty
            };

            var (rendered, _, renderCode) = await _emailTemplateRenderer.RenderAsync("bulk_email", campId, bulkVariables, cancellationToken);
            return renderCode == 200 && rendered != null
                ? (rendered.Subject, rendered.Body)
                : (subject, await _emailTemplateRenderer.AppendSignatureAsync(bodyForTemplate, campId, cancellationToken));
        }

        // One e-mail per parent address (siblings share a parent: no duplicate e-mails with attachments); every covered application still gets an entry in its e-mail history.
        var recipientGroups = recipients
            .Where(a => !string.IsNullOrWhiteSpace(a.Parent?.Email))
            .GroupBy(a => a.Parent!.Email.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToList();

        // A text without a variable is the same for everybody: it is rendered once. One with variables is rendered for each address.
        var perRecipient = ReplyVariables.Uses(request.Subject) || ReplyVariables.Uses(request.Body);
        var context = perRecipient
            ? await LoadContextAsync(camp, recipientGroups.SelectMany(g => g).ToList(), usesMissingItems, cancellationToken)
            : null;
        var (sharedSubject, sharedBody) = perRecipient ? (string.Empty, string.Empty) : await RenderMessageAsync(request.Subject, request.Body);

        // Resolve verified delivery overrides only after grouping by account. Two families can share a contact mailbox.
        var preferences = await _applicationRepository.GetParentMailPreferencesAsync(
            [.. recipientGroups.Select(g => g.First().ParentId).Distinct()], cancellationToken);
        var messages = new List<ParentMessage>();
        foreach (var group in recipientGroups)
        {
            var applications = group.ToList();
            var (bulkSubject, bulkBody) = context is null
                ? (sharedSubject, sharedBody)
                : await RenderForGroupAsync(camp, applications, context, request, RenderMessageAsync);
            // Readiness can include payment information, which only the account holder may receive.
            var preference = usesMissingItems ? null : preferences.GetValueOrDefault(applications[0].ParentId);
            messages.Add(new ParentMessage(group.Key, applications, bulkSubject, bulkBody, preference));
        }

        var queuedCount = await QueueMessagesAsync(camp, userId, "bulk_email", messages, attachments, cancellationToken);
        var sendLogId = await LogSendAsync(campId, userId, request.Subject, request.Body, queuedCount, cancellationToken);

        var response = new BulkEmailResponse
        {
            RecipientCount = queuedCount,
            EmailSendLogId = sendLogId
        };

        return (response, null, 202);
    }

    /// <summary>One e-mail to the address of a parent: the applications it covers (siblings share an address) and its rendered subject and body.</summary>
    private sealed record ParentMessage(string Address, List<CampApplication> Applications, string Subject, string Body, ParentMailPreference? Preference = null);

    /// <summary>
    /// Puts the messages in the outbox, one per parent address, in the name of the organizer, and writes every covered application an entry in its e-mail history (one message can cover several
    /// applications of a parent, so the replies go to the address of the event, without the token of any). Shared by the bulk e-mail and the urge of a missing document (D-142): one mechanism for
    /// both, so the identity of the organizer, the outbox and the history are one place. Returns the number of logical recipients, not the number of deliveries.
    /// </summary>
    private async Task<int> QueueMessagesAsync(
        Camp camp, Guid userId, string templateCode, IReadOnlyList<ParentMessage> messages, List<EmailAttachment>? attachments, CancellationToken cancellationToken)
    {
        var queuedCount = 0;
        var identity = await _mailIdentityService.GetAsync(camp, cancellationToken);
        foreach (var message in messages)
        {
            var preference = message.Preference;
            var contact = preference?.ContactEmail.Trim();
            if (string.IsNullOrEmpty(contact) || string.Equals(message.Address, contact, StringComparison.OrdinalIgnoreCase))
                contact = null;

            var target = contact is null ? ParentMailTarget.Account : ParentMailTarget.Contact;
            if (await QueueDeliveryAsync(message, contact ?? message.Address, target) is not { } originalId)
                continue;
            queuedCount++;

            // Separate outbox rows and message ids: SMTP retries and delivery reports affect only the failed delivery.
            if (contact is not null && preference!.CopyToAccount)
                await QueueDeliveryAsync(message, message.Address, ParentMailTarget.AccountCopy, originalId);
        }
        return queuedCount;

        async Task<Guid?> QueueDeliveryAsync(ParentMessage message, string address, ParentMailTarget target, Guid? threadKey = null)
        {
            var emailMessage = new EmailMessage
            {
                TemplateCode = templateCode,
                To = address,
                ToName = address,
                Subject = message.Subject,
                Body = message.Body,
                ReplyTo = identity.ReplyTo,
                ReplyToName = identity.ReplyToName,
                OrganizerId = identity.OrganizerId,
                CorrelationId = message.Applications[0].Id,
                Attachments = attachments ?? new()
            };

            if (!await _emailQueueService.PublishEmailAsync(emailMessage, cancellationToken))
                return null;

            foreach (var application in message.Applications)
            {
                await _applicationEmailLogRepository.AddAsync(SentEmailLog.Create(
                    application.Id, emailMessage, ApplicationEmailType.Custom, _timeProvider.GetUtcNow().UtcDateTime, userId,
                    threadKey: threadKey, mailTarget: target), cancellationToken);
            }
            await _applicationEmailLogRepository.SaveChangesAsync(cancellationToken);
            return emailMessage.MessageId;
        }
    }

    /// <summary>The entry of the send in the history of the e-mails of the event (<see cref="EmailSendLog"/>).</summary>
    private async Task<Guid> LogSendAsync(Guid campId, Guid userId, string subject, string body, int recipientCount, CancellationToken cancellationToken)
    {
        var log = new EmailSendLog
        {
            Id = Guid.NewGuid(),
            CampId = campId,
            SentByUserId = userId,
            Subject = subject,
            Body = body,
            RecipientCount = recipientCount,
            SentAt = _timeProvider.GetUtcNow().UtcDateTime,
            CreatedAt = _timeProvider.GetUtcNow().UtcDateTime
        };

        await _emailSendLogRepository.AddAsync(log, cancellationToken);
        await _emailSendLogRepository.SaveChangesAsync(cancellationToken);
        return log.Id;
    }

    /// <summary>The names, the guardians and (when the text asks for them) the open items of the applications of the recipients, read for all of them at once.</summary>
    private sealed record ReplyContext(
        Dictionary<Guid, ChildInfo> Children,
        Dictionary<Guid, PrimaryGuardian> Guardians,
        IReadOnlyDictionary<Guid, IReadOnlyList<ReadinessItemResponse>> Items);

    private static bool UsesMissingItems(string text) => ReplyVariables.Used(text).Contains(ReplyVariables.MissingItems);

    private async Task<ReplyContext> LoadContextAsync(Camp camp, List<CampApplication> applications, bool withItems, CancellationToken cancellationToken)
    {
        var ids = applications.Select(a => a.Id).ToList();
        var children = await ParticipantLookups.LoadChildInfosAsync(_childInfoRepository, ids, cancellationToken);
        var guardians = await ParticipantLookups.LoadPrimaryGuardiansAsync(_primaryGuardianRepository, ids, cancellationToken);
        var items = withItems
            ? await _readiness.GetItemsAsync(camp, applications, ReadinessAudience.Parent, cancellationToken)
            : new Dictionary<Guid, IReadOnlyList<ReadinessItemResponse>>();
        return new ReplyContext(children, guardians, items);
    }

    private static ReplyRecipient RecipientOf(CampApplication application, ReplyContext context) => new(
        application.Id,
        context.Children.TryGetValue(application.Id, out var child) ? $"{child.FirstName} {child.LastName}".Trim() : null,
        ApplicationContact.NameOf(context.Guardians.GetValueOrDefault(application.Id)),
        context.Items.TryGetValue(application.Id, out var items) ? items : [],
        ApplicationReadinessCalculator.Applies(application));

    private Dictionary<string, string> ValuesOf(Camp camp, List<CampApplication> applications, ReplyContext context) =>
        ReplyVariableValues.For(
            camp,
            [.. applications.Select(a => RecipientOf(a, context))],
            _emailTemplateRenderer.BuildParentApplicationUrl(applications[0].Id),
            _emailTemplateRenderer.BuildParentApplicationsUrl());

    private async Task<(string Subject, string Body)> RenderForGroupAsync(
        Camp camp, List<CampApplication> applications, ReplyContext context, BulkEmailRequest request, Func<string, string, Task<(string Subject, string Body)>> render)
    {
        var values = ValuesOf(camp, applications, context);
        return await render(ReplyVariables.RenderSubject(request.Subject, values), ReplyVariables.Render(request.Body, values));
    }

    public async Task<(BulkEmailPreviewResponse? Response, string? Error, int StatusCode)> PreviewAsync(
        Guid campId, Guid userId, bool isAdmin, BulkEmailPreviewRequest request, CancellationToken cancellationToken = default)
    {
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        var access = ResourceAccess.ForCampWork(camp, new Caller(userId, isAdmin, _team), AccessIntent.Read);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var usesMissingItems = UsesMissingItems(request.Subject) || UsesMissingItems(request.Body);
        if (_team?.Role is not null && usesMissingItems)
            return (null, ResourceAccess.AccessDenied, 403);

        var requested = request.ApplicationIds is { Count: > 0 } ? request.ApplicationIds.Append(request.ApplicationId).Distinct().ToList() : [request.ApplicationId];
        var selected = await _applicationRepository.GetByIdsAndCampIdAsync(requested, campId, cancellationToken);
        var application = selected.FirstOrDefault(a => a.Id == request.ApplicationId);
        if (application is null)
        {
            return (null, "Přihláška nenalezena.", 404);
        }

        // What the parent of this application would get: a parent whose applications are among the selected ones gets one message for all of them (the names and the missing items of each),
        // exactly as the send groups them by the address.
        var address = application.Parent?.Email?.Trim();
        var group = string.IsNullOrEmpty(address)
            ? [application]
            : selected.Where(a => a.Id == application.Id || string.Equals(a.Parent?.Email?.Trim(), address, StringComparison.OrdinalIgnoreCase)).ToList();
        var context = await LoadContextAsync(camp, group, usesMissingItems, cancellationToken);
        var values = ValuesOf(camp, group, context);
        var recipients = group.Select(a => RecipientOf(a, context)).ToList();
        return (new BulkEmailPreviewResponse
        {
            Subject = ReplyVariables.RenderSubject(request.Subject, values),
            Body = ReplyVariables.Render(request.Body, values),
            ChildName = NullIfEmpty(ReplyVariableValues.JoinNames(recipients.Select(r => r.ChildName))),
            GuardianName = NullIfEmpty(values[ReplyVariables.GuardianName]),
            ApplicationCount = group.Count,
            UnknownVariables = [.. ReplyVariables.Unknown(request.Subject).Concat(ReplyVariables.Unknown(request.Body)).Distinct(StringComparer.Ordinal)],
        }, null, 200);
    }

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;

    public async Task<(BulkEmailRecipientsResponse? Response, string? Error, int StatusCode)> ListRecipientsAsync(
        Guid campId, Guid userId, bool isAdmin, IReadOnlyCollection<Guid> applicationIds, CancellationToken cancellationToken = default)
    {
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        var access = ResourceAccess.ForCampWork(camp, new Caller(userId, isAdmin, _team), AccessIntent.Read);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var applications = await _applicationRepository.GetByIdsAndCampIdAsync([.. applicationIds.Distinct()], campId, cancellationToken);
        var context = await LoadContextAsync(camp, applications, false, cancellationToken);
        var items = applications
            .Select(a =>
            {
                var recipient = RecipientOf(a, context);
                return new BulkEmailRecipientResponse
                {
                    ApplicationId = a.Id,
                    ChildName = recipient.ChildName,
                    GuardianName = recipient.GuardianName,
                    HasParentEmail = !string.IsNullOrWhiteSpace(a.Parent?.Email),
                };
            })
            .OrderBy(i => i.ChildName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(i => i.GuardianName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return (new BulkEmailRecipientsResponse
        {
            Items = items,
            ParentCount = applications.Where(a => !string.IsNullOrWhiteSpace(a.Parent?.Email)).Select(a => a.Parent!.Email.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
        }, null, 200);
    }
}
