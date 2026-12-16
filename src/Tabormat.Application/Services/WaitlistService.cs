using System.Globalization;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IWaitlistService"/>
public class WaitlistService : IWaitlistService
{
    /// <summary>The system template of the e-mail that offers a place to a parent (editable per event like the other e-mails of the organizer).</summary>
    public const string OfferTemplateCode = "waitlist_offer";

    /// <summary>The value of the header <c>X-Tabormat-Notification</c> of the e-mails to the organizer: the mailbox guard drops what carries it (D-096).</summary>
    public const string NotificationKind = "waitlist";

    private readonly IApplicationRepository _applications;
    private readonly ICampRepository _camps;
    private readonly IWaitlistOfferRepository _offers;
    private readonly IChildInfoRepository _childInfos;
    private readonly IPrimaryGuardianRepository _guardians;
    private readonly IEmailQueueService _emailQueue;
    private readonly IEmailTemplateRenderer _renderer;
    private readonly IApplicationEmailLogRepository _emailLogs;
    private readonly IOrganizerMailIdentityService _mailIdentity;
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public WaitlistService(
        IApplicationRepository applications,
        ICampRepository camps,
        IWaitlistOfferRepository offers,
        IChildInfoRepository childInfos,
        IPrimaryGuardianRepository guardians,
        IEmailQueueService emailQueue,
        IEmailTemplateRenderer renderer,
        IApplicationEmailLogRepository emailLogs,
        IOrganizerMailIdentityService mailIdentity,
        IUnitOfWork unitOfWork,
        TimeProvider timeProvider)
    {
        _applications = applications;
        _camps = camps;
        _offers = offers;
        _childInfos = childInfos;
        _guardians = guardians;
        _emailQueue = emailQueue;
        _renderer = renderer;
        _emailLogs = emailLogs;
        _mailIdentity = mailIdentity;
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
    }

    private const string NoOpenOfferError = "K této přihlášce není otevřená žádná nabídka místa.";
    private const string OfferLapsedError = "Nabídka místa už vypršela.";
    private const string AlreadyOfferedError = "Této přihlášce už bylo místo nabídnuto, čeká se na odpověď rodiče.";
    private const string NotWaitingError = "Místo lze nabídnout jen přihlášce, která čeká na místo.";
    private const string CapacityReducedError = "Kapacita byla mezitím snížena a místo už není k dispozici. Obraťte se na pořadatele.";

    private static string NoPlaceFreeError(EventType eventType) =>
        $"Kapacita {EventTypeLabelService.GetName(eventType, CzechCase.Genitive)} je naplněna, žádné místo není volné. Místo se uvolní, když někdo přihlášku zruší nebo odmítne nabídku.";

    private static string CampCancelledError(EventType eventType)
    {
        var suffix = EventTypeLabelService.GetPastParticipleSuffix(eventType);
        return $"{EventTypeLabelService.GetNameCapitalized(eventType, CzechCase.Nominative)} byl{suffix} zrušen{suffix}, na nabídku místa nelze odpovědět.";
    }

    public async Task<(WaitlistResponse? Response, string? Error, int StatusCode)> GetWaitlistAsync(
        Guid campId, Guid userId, bool isAdmin, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        (page, pageSize) = Paging.Normalize(page, pageSize);

        var camp = await _camps.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        var access = ResourceAccess.ForCamp(camp, new Caller(userId, isAdmin), AccessIntent.Read);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // The line is the whole list in the order of WaitlistRules (so the positions of one page are the true ones); the page only cuts it.
        var waiting = await _applications.GetWaitlistedByCampIdAsync(campId, cancellationToken);
        var positions = WaitlistRules.Positions(waiting.Select(a => (a.Id, a.SubmittedAt!.Value)));
        var pageItems = waiting.OrderBy(a => positions[a.Id]).Skip((page - 1) * pageSize).Take(pageSize).ToList();

        var ids = pageItems.Select(a => a.Id).ToList();
        var children = await ParticipantLookups.LoadChildInfosAsync(_childInfos, ids, cancellationToken);
        var guardians = await ParticipantLookups.LoadPrimaryGuardiansAsync(_guardians, ids, cancellationToken);
        var offers = await _offers.GetLatestByApplicationIdsAsync(ids, cancellationToken);
        var occupied = await _camps.CountOccupiedPlacesAsync(campId, cancellationToken);

        var items = pageItems.Select(a =>
        {
            children.TryGetValue(a.Id, out var child);
            guardians.TryGetValue(a.Id, out var guardian);
            offers.TryGetValue(a.Id, out var offer);
            return new WaitlistEntryResponse
            {
                ApplicationId = a.Id,
                Position = positions[a.Id],
                ChildFirstName = child?.FirstName,
                ChildLastName = child?.LastName,
                Age = child is null ? null : ParticipantLookups.CalculateAge(child.DateOfBirth, camp.StartDate),
                GuardianName = ApplicationContact.NameOf(guardian),
                ParentEmail = ApplicationContact.EmailOf(guardian, a),
                ParentPhone = ApplicationContact.PhoneOf(guardian),
                SubmittedAt = a.SubmittedAt!.Value,
                Offer = offer is null ? null : ToResponse(offer, camp.Id)
            };
        }).ToList();

        return (new WaitlistResponse
        {
            CampId = camp.Id,
            Capacity = camp.Capacity,
            OccupiedPlaces = occupied,
            FreePlaces = Math.Max(0, camp.Capacity - occupied),
            AllowWaitlist = camp.AllowWaitlist,
            WaitlistOfferDays = camp.WaitlistOfferDays,
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = waiting.Count
        }, null, 200);
    }

    // D-023: the offer and the e-mail it queues in the outbox (same DbContext) are committed in one transaction.
    public Task<(WaitlistOfferResponse? Response, string? Error, int StatusCode)> OfferPlaceAsync(
        Guid applicationId, Guid userId, bool isAdmin = false, CancellationToken cancellationToken = default) =>
        _unitOfWork.ExecuteInTransactionAsync(ct => OfferPlaceCoreAsync(applicationId, new Caller(userId, isAdmin), ct), cancellationToken);

    private async Task<(WaitlistOfferResponse? Response, string? Error, int StatusCode)> OfferPlaceCoreAsync(
        Guid applicationId, Caller organizer, CancellationToken cancellationToken)
    {
        var application = await _applications.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, ResourceAccess.ApplicationNotFound, 404);
        }

        var access = ResourceAccess.ForApplicationAsOrganizer(application, organizer, AccessIntent.Write, "Nemáte oprávnění nabídnout místo u této přihlášky.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var camp = application.Camp;
        if (camp.DeletedAt is not null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        if (application.Status != ApplicationStatus.Waitlisted)
        {
            return (null, NotWaitingError, 400);
        }

        string? error = null;
        var statusCode = 200;
        WaitlistOffer? offer = null;
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        // The free place and the offer that takes it are decided together under the camp lock, as a submission is: two offers racing for the last place
        // cannot both get it.
        await _camps.ExecuteWithCampLockAsync(camp.Id, async lockState =>
        {
            var open = (await _offers.GetPendingByApplicationIdsAsync([application.Id], cancellationToken)).FirstOrDefault();
            if (open is not null)
            {
                if (open.ExpiresAt > now)
                {
                    (error, statusCode) = (AlreadyOfferedError, 409);
                    return;
                }

                // Lapsed, only the background service has not closed it yet: closed here, before the new offer (one open offer per application is a unique index).
                open.Status = WaitlistOfferStatus.Expired;
                open.ClosedAt = now;
                await _offers.SaveChangesAsync(cancellationToken);
            }

            // The capacity and the days of the offer are the ones of the moment of the lock, not of the event loaded before it: the organizer may have changed them meanwhile (D-133).
            if (await _camps.CountOccupiedPlacesAsync(camp.Id, cancellationToken) >= lockState.Capacity)
            {
                (error, statusCode) = (NoPlaceFreeError(camp.EventType), 400);
                return;
            }

            // The application row is written too: a parent who cancels at the same moment loses or wins the race by its version, never both.
            application.UpdatedAt = now;
            offer = new WaitlistOffer
            {
                Id = Guid.NewGuid(),
                ApplicationId = application.Id,
                OfferedAt = now,
                OfferedByUserId = organizer.UserId,
                ExpiresAt = now.AddDays(lockState.WaitlistOfferDays),
                Status = WaitlistOfferStatus.Pending
            };
            await _offers.AddAsync(offer, cancellationToken);
            await _offers.SaveChangesAsync(cancellationToken);
        }, cancellationToken);

        if (error is not null || offer is null)
        {
            return (null, error, statusCode);
        }

        await QueueOfferEmailAsync(application, offer, organizer.UserId, cancellationToken);
        return (ToResponse(offer, camp.Id), null, 201);
    }

    // D-023: the answer and what it sets in motion are committed in one transaction.
    public Task<(WaitlistOfferAnswerResponse? Response, string? Error, int StatusCode)> AcceptOfferAsync(
        Guid applicationId, Guid parentUserId, bool isAdmin = false, CancellationToken cancellationToken = default) =>
        _unitOfWork.ExecuteInTransactionAsync(ct => AnswerOfferCoreAsync(applicationId, new Caller(parentUserId, isAdmin), accept: true, ct), cancellationToken);

    public Task<(WaitlistOfferAnswerResponse? Response, string? Error, int StatusCode)> DeclineOfferAsync(
        Guid applicationId, Guid parentUserId, bool isAdmin = false, CancellationToken cancellationToken = default) =>
        _unitOfWork.ExecuteInTransactionAsync(ct => AnswerOfferCoreAsync(applicationId, new Caller(parentUserId, isAdmin), accept: false, ct), cancellationToken);

    private async Task<(WaitlistOfferAnswerResponse? Response, string? Error, int StatusCode)> AnswerOfferCoreAsync(
        Guid applicationId, Caller parent, bool accept, CancellationToken cancellationToken)
    {
        var application = await _applications.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, ResourceAccess.ApplicationNotFound, 404);
        }

        var access = ResourceAccess.ForApplicationWrite(application, parent, "Nemáte oprávnění odpovědět na nabídku místa u této přihlášky.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var camp = application.Camp;
        if (camp.DeletedAt is not null)
        {
            return (null, CampCancelledError(camp.EventType), 400);
        }

        string? error = null;
        var statusCode = 200;
        WaitlistOffer? answered = null;
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        // Accepting takes the place the offer holds: the check of the capacity and the change of the status are one step under the camp lock.
        await _camps.ExecuteWithCampLockAsync(camp.Id, async lockState =>
        {
            var offer = (await _offers.GetPendingByApplicationIdsAsync([application.Id], cancellationToken)).FirstOrDefault();
            if (offer is null || application.Status != ApplicationStatus.Waitlisted)
            {
                (error, statusCode) = (NoOpenOfferError, 400);
                return;
            }

            if (offer.ExpiresAt <= now)
            {
                // A late answer closes the offer as the service would have, and the organizer hears about it as if it had.
                await CloseAsExpiredAsync(offer, application, now, cancellationToken);
                (error, statusCode) = (OfferLapsedError, 400);
                return;
            }

            // The open offer is counted among the occupied places, so this one is not taken twice; the capacity may only have been lowered since, and it is read under the lock (D-133).
            if (accept && await _camps.CountOccupiedPlacesAsync(camp.Id, cancellationToken) - 1 >= lockState.Capacity)
            {
                (error, statusCode) = (CapacityReducedError, 409);
                return;
            }

            // The application row is written on a decline too: a cancellation at the same moment loses or wins the race by its version.
            application.UpdatedAt = now;
            offer.ClosedAt = now;
            offer.Status = accept ? WaitlistOfferStatus.Accepted : WaitlistOfferStatus.Declined;
            if (accept)
            {
                application.Status = ApplicationStatus.New;
            }

            await _offers.SaveChangesAsync(cancellationToken);
            answered = offer;
        }, cancellationToken);

        if (error is not null || answered is null)
        {
            return (null, error, statusCode);
        }

        if (!accept)
        {
            await NotifyOrganizerAboutAnswerAsync(application, "Rodič odmítl nabídnuté místo", "odmítl nabídnuté místo", cancellationToken);
        }

        return (new WaitlistOfferAnswerResponse
        {
            ApplicationId = application.Id,
            CampId = camp.Id,
            Status = application.Status,
            OfferStatus = answered.Status
        }, null, 200);
    }

    public async Task<int> CancelOpenOffersAsync(IReadOnlyCollection<Guid> applicationIds, CancellationToken cancellationToken = default)
    {
        var open = await _offers.GetPendingByApplicationIdsAsync(applicationIds, cancellationToken);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var released = 0;
        foreach (var offer in open)
        {
            offer.ClosedAt = now;
            if (offer.ExpiresAt <= now)
            {
                // The time of the offer had passed and only nobody had closed it: it lapsed, it was not withdrawn, and it holds no place that could be freed now. The organizer
                // hears that it lapsed, as the background service would have told them (the application is leaving the line, so the message does not say that it stays).
                offer.Status = WaitlistOfferStatus.Expired;
                await NotifyOrganizerAboutLapsedOfferOfLeavingApplicationAsync(offer, cancellationToken);
                continue;
            }

            offer.Status = WaitlistOfferStatus.Cancelled;
            released++;
        }

        return released;
    }

    public async Task NotifyFreePlaceAsync(Guid campId, CancellationToken cancellationToken = default)
    {
        var camp = await _camps.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null || camp.DeletedAt is not null)
        {
            return;
        }

        var (free, waiting) = await FreePlaceAndWaitingAsync(camp, cancellationToken);
        if (free <= 0 || waiting <= 0)
        {
            return;
        }

        await SendToOrganizerAsync(camp, $"Uvolnilo se místo – {camp.Name}",
            $"U akce {camp.Name} se uvolnilo místo. {FreePlaceSentence(free, waiting)} {WaitlistLinkSentence(camp)}", cancellationToken);
    }

    public Task<List<Guid>> GetDueOfferIdsAsync(int take, CancellationToken cancellationToken = default) =>
        _offers.GetDueIdsAsync(_timeProvider.GetUtcNow().UtcDateTime, take, cancellationToken);

    public Task<bool> ExpireOfferAsync(Guid offerId, CancellationToken cancellationToken = default) =>
        _unitOfWork.ExecuteInTransactionAsync(ct => ExpireOfferCoreAsync(offerId, ct), cancellationToken);

    private async Task<bool> ExpireOfferCoreAsync(Guid offerId, CancellationToken cancellationToken)
    {
        var offer = await _offers.GetByIdWithContextAsync(offerId, cancellationToken);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (offer is null || offer.Status != WaitlistOfferStatus.Pending || offer.ExpiresAt > now)
        {
            return false;
        }

        await CloseAsExpiredAsync(offer, offer.Application, now, cancellationToken);
        return true;
    }

    // The offer lapsed: closed, the application stays on the waitlist where it was, and the organizer learns that the place is free (again).
    private async Task CloseAsExpiredAsync(WaitlistOffer offer, CampApplication application, DateTime now, CancellationToken cancellationToken)
    {
        offer.Status = WaitlistOfferStatus.Expired;
        offer.ClosedAt = now;
        await _offers.SaveChangesAsync(cancellationToken);
        await NotifyOrganizerAboutAnswerAsync(application, "Nabídka místa vypršela", "na nabídku místa neodpověděl a nabídka vypršela", cancellationToken);
    }

    private async Task NotifyOrganizerAboutLapsedOfferOfLeavingApplicationAsync(WaitlistOffer offer, CancellationToken cancellationToken)
    {
        var context = await _offers.GetByIdWithContextAsync(offer.Id, cancellationToken);
        if (context is null)
        {
            return;
        }

        var camp = context.Application.Camp;
        var child = await _childInfos.GetByApplicationIdAsync(context.ApplicationId, cancellationToken);
        var whose = child is null ? "Rodič" : $"Rodič dítěte {child.FirstName} {child.LastName}";
        await SendToOrganizerAsync(camp, $"Nabídka místa vypršela – {camp.Name}",
            $"{whose} ({camp.Name}) na nabídku místa neodpověděl a nabídka vypršela. Přihláška ze seznamu náhradníků odešla, místo je volné. {WaitlistLinkSentence(camp)}", cancellationToken);
    }

    private async Task NotifyOrganizerAboutAnswerAsync(CampApplication application, string subject, string what, CancellationToken cancellationToken)
    {
        var camp = application.Camp;
        var child = await _childInfos.GetByApplicationIdAsync(application.Id, cancellationToken);
        var whose = child is null ? "Rodič" : $"Rodič dítěte {child.FirstName} {child.LastName}";
        var (free, waiting) = await FreePlaceAndWaitingAsync(camp, cancellationToken);
        var text = $"{whose} ({camp.Name}) {what}. Přihláška zůstává mezi náhradníky. "
                   + (free > 0 && waiting > 0 ? $"{FreePlaceSentence(free, waiting)} {WaitlistLinkSentence(camp)}" : "Žádné další místo se nenabízí.");
        await SendToOrganizerAsync(camp, $"{subject} – {camp.Name}", text, cancellationToken);
    }

    private async Task<(int Free, int WaitingWithoutOffer)> FreePlaceAndWaitingAsync(Camp camp, CancellationToken cancellationToken)
    {
        var free = camp.Capacity - await _camps.CountOccupiedPlacesAsync(camp.Id, cancellationToken);
        return (free, await _camps.CountWaitingWithoutOfferAsync(camp.Id, cancellationToken));
    }

    private static string FreePlaceSentence(int free, int waiting) =>
        $"Volných míst: {free.ToString(CultureInfo.InvariantCulture)}, náhradníků čeká: {waiting.ToString(CultureInfo.InvariantCulture)}.";

    private string WaitlistLinkSentence(Camp camp) =>
        $"Místo nabídnete v sekci Náhradníci: {_renderer.BuildOrganizerCampUrl(camp.Id)}?tab=waitlist";

    // An e-mail to the organizer is an account e-mail, not one of the organizer's to a parent: it has no per-event template and no organizer's sender identity.
    private async Task SendToOrganizerAsync(Camp camp, string subject, string text, CancellationToken cancellationToken)
    {
        var to = camp.Organizer?.ContactEmail?.Trim();
        // An address of the reserved domain .invalid (AnonymizedAccount) cannot be delivered.
        if (string.IsNullOrEmpty(to) || to.Any(char.IsControl) || AnonymizedAccount.IsUndeliverable(to))
        {
            return;
        }

        await _emailQueue.PublishEmailAsync(new EmailMessage
        {
            TemplateCode = "waitlist_organizer",
            NoticeToOrganizerId = camp.OrganizerId,
            To = to,
            ToName = camp.Organizer!.OrganizationName,
            Subject = subject,
            Body = EmailHtml.TextToHtml(text),
            Headers = new Dictionary<string, string>
            {
                ["Auto-Submitted"] = "auto-generated",
                [InboundMailRules.NotificationHeader] = NotificationKind
            }
        }, cancellationToken);
    }

    private async Task QueueOfferEmailAsync(CampApplication application, WaitlistOffer offer, Guid organizerUserId, CancellationToken cancellationToken)
    {
        var camp = application.Camp;
        var validUntil = PragueTime.ToPragueTime(offer.ExpiresAt).ToString("d. M. yyyy H:mm", CultureInfo.GetCultureInfo("cs-CZ"));
        var parentUrl = _renderer.BuildParentApplicationUrl(application.Id);
        var fallbackSubject = $"Nabízíme Vám místo – {camp.Name}";
        var fallbackBody = $"Uvolnilo se místo a pořadatel Vám ho nabízí ({EmailHtml.Encode(camp.Name)}). Místo je pro Vás rezervované do {validUntil}. "
                           + $"Přijměte nebo odmítněte ho v přihlášce: {EmailHtml.Encode(parentUrl)}";

        var child = await _childInfos.GetByApplicationIdAsync(application.Id, cancellationToken);
        var variables = new Dictionary<string, string>
        {
            ["campName"] = camp.Name,
            ["childName"] = child?.FirstName ?? string.Empty,
            ["childSurname"] = child?.LastName ?? string.Empty,
            ["organizerName"] = camp.Organizer?.OrganizationName ?? string.Empty,
            ["organizerEmail"] = camp.Organizer?.ContactEmail ?? string.Empty,
            ["organizerPhone"] = camp.Organizer?.ContactPhone ?? string.Empty,
            ["offerValidUntil"] = validUntil,
            ["applicationUrl"] = _renderer.BuildOrganizerApplicationUrl(application.CampId, application.Id),
            ["parentApplicationUrl"] = parentUrl
        };
        CampEmailVariables.AddTo(variables, camp);

        var (rendered, _, renderStatusCode) = await _renderer.RenderAsync(OfferTemplateCode, application.CampId, variables, cancellationToken);

        var identity = await _mailIdentity.GetAsync(camp, cancellationToken);
        var emailMessage = new EmailMessage
        {
            TemplateCode = OfferTemplateCode,
            To = application.Parent?.Email ?? string.Empty,
            ToName = application.Parent?.Email ?? string.Empty,
            Subject = renderStatusCode == 200 && rendered != null ? rendered.Subject : fallbackSubject,
            Body = renderStatusCode == 200 && rendered != null ? rendered.Body : await _renderer.AppendSignatureAsync(fallbackBody, application.CampId, cancellationToken),
            ReplyTo = identity.ReplyTo,
            ReplyToName = identity.ReplyToName,
            OrganizerId = identity.OrganizerId,
            CorrelationId = application.Id
        };

        // History entry only for an e-mail that was actually queued (domain#19).
        if (await _emailQueue.PublishEmailAsync(emailMessage, cancellationToken))
        {
            await _emailLogs.AddAsync(new ApplicationEmailLog
            {
                Id = Guid.NewGuid(),
                ApplicationId = application.Id,
                Subject = emailMessage.Subject,
                BodyPreview = EmailLogPreview.Truncate(emailMessage.Subject),
                EmailType = ApplicationEmailType.System,
                SentAt = _timeProvider.GetUtcNow().UtcDateTime,
                SentByUserId = organizerUserId,
                TemplateCode = OfferTemplateCode,
                EmailMessageId = emailMessage.MessageId
            }, cancellationToken);
            await _emailLogs.SaveChangesAsync(cancellationToken);
        }
    }

    private static WaitlistOfferResponse ToResponse(WaitlistOffer offer, Guid campId) => new()
    {
        OfferId = offer.Id,
        ApplicationId = offer.ApplicationId,
        CampId = campId,
        Status = offer.Status,
        OfferedAt = offer.OfferedAt,
        ExpiresAt = offer.ExpiresAt
    };
}
