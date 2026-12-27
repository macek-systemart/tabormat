using System.Net;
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
/// Životní cyklus přihlášky: založení draftu, odeslání a zrušení rodičem, změna stavu pořadatelem (jednotlivě
/// i hromadně) včetně e-mailů rodiči a záznamu do historie e-mailů přihlášky.
/// </summary>
public class ApplicationLifecycleService : IApplicationLifecycleService
{
    private readonly TeamAccess? _team;
    private readonly IApplicationRepository _applicationRepository;
    private readonly ICampRepository _campRepository;
    private readonly IEmailQueueService _emailQueueService;
    private readonly IInvoiceRepository _invoiceRepository;
    private readonly IChildInfoRepository _childInfoRepository;
    private readonly IEmailTemplateRenderer _emailTemplateRenderer;
    private readonly IApplicationEmailLogRepository _applicationEmailLogRepository;
    private readonly IApplicationConsentsRepository _consentsRepository;
    private readonly IOrganizerPrivacyPolicyRepository _privacyPolicyRepository;
    private readonly IOrganizerConsentTextsRepository _consentTextsRepository;
    private readonly IApplicationSubmissionValidator _submissionValidator;
    private readonly IOrganizerMailIdentityService _mailIdentityService;
    private readonly IWaitlistService _waitlistService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IChildProfileService _profiles;
    private readonly TimeProvider _timeProvider;

    /// <summary>Kolik rozpracovaných (neodeslaných) přihlášek smí mít rodič na jeden tábor.</summary>
    public const int MaxOpenDraftsPerCamp = 10;

    public ApplicationLifecycleService(
        IApplicationRepository applicationRepository,
        ICampRepository campRepository,
        IEmailQueueService emailQueueService,
        IInvoiceRepository invoiceRepository,
        IChildInfoRepository childInfoRepository,
        IEmailTemplateRenderer emailTemplateRenderer,
        IApplicationEmailLogRepository applicationEmailLogRepository,
        IApplicationConsentsRepository consentsRepository,
        IOrganizerPrivacyPolicyRepository privacyPolicyRepository,
        IOrganizerConsentTextsRepository consentTextsRepository,
        IApplicationSubmissionValidator submissionValidator,
        IOrganizerMailIdentityService mailIdentityService,
        IWaitlistService waitlistService,
        IUnitOfWork unitOfWork,
        IChildProfileService profiles,
        TimeProvider timeProvider,
        TeamAccess? team = null)
    {
        _team = team;
        _applicationRepository = applicationRepository;
        _campRepository = campRepository;
        _emailQueueService = emailQueueService;
        _invoiceRepository = invoiceRepository;
        _childInfoRepository = childInfoRepository;
        _emailTemplateRenderer = emailTemplateRenderer;
        _applicationEmailLogRepository = applicationEmailLogRepository;
        _consentsRepository = consentsRepository;
        _privacyPolicyRepository = privacyPolicyRepository;
        _consentTextsRepository = consentTextsRepository;
        _submissionValidator = submissionValidator;
        _mailIdentityService = mailIdentityService;
        _waitlistService = waitlistService;
        _unitOfWork = unitOfWork;
        _profiles = profiles;
        _timeProvider = timeProvider;
    }

    public async Task<(CreateApplicationResponse? Response, string? Error, int StatusCode)> CreateApplicationAsync(
        Guid campId,
        Guid parentUserId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        var access = ResourceAccess.ForOwnWrite(new Caller(parentUserId, isAdmin));
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var camp = await _campRepository.GetByIdAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        if (!camp.IsRegistrationOpen)
        {
            return (null, RegistrationClosedError(camp.EventType), 400);
        }

        // Místo drží jen odeslané přihlášky; drafty kapacitu neblokují (atomicky se ověřuje až při odeslání). Plný tábor
        // s čekací listinou draft přijme: přihláška skončí jako náhradník (D-128).
        var occupiedPlaces = await _campRepository.CountOccupiedPlacesAsync(campId, cancellationToken);
        if (occupiedPlaces >= camp.Capacity && !camp.AllowWaitlist)
        {
            return (null, CapacityFullError(camp.EventType), 400);
        }

        var openDrafts = await _applicationRepository.CountOpenDraftsAsync(campId, parentUserId, cancellationToken);
        if (openDrafts >= MaxOpenDraftsPerCamp)
        {
            return (null, $"Na {EventTypeLabelService.GetDemonstrativeName(camp.EventType, CzechCase.Accusative)} už máte {openDrafts} rozpracovaných přihlášek. Dokončete nebo zrušte některou z nich v sekci Moje přihlášky.", 400);
        }

        var application = new CampApplication
        {
            Id = Guid.NewGuid(),
            CampId = campId,
            ParentId = parentUserId,
            Status = ApplicationStatus.New,
            SubmittedAt = null,
            CreatedAt = _timeProvider.GetUtcNow().UtcDateTime,
            UpdatedAt = _timeProvider.GetUtcNow().UtcDateTime
        };

        await _applicationRepository.AddAsync(application, cancellationToken);
        await _applicationRepository.SaveChangesAsync(cancellationToken);

        var response = new CreateApplicationResponse
        {
            ApplicationId = application.Id,
            CampId = application.CampId,
            Status = application.Status
        };

        return (response, null, 201);
    }

    // D-023: the business change and the e-mails it queues in the outbox (same DbContext) are committed in one
    // transaction - a failure in between leaves neither.
    public Task<(SubmitApplicationResponse? Response, string? Error, int StatusCode)> SubmitApplicationAsync(
        Guid applicationId,
        Guid parentUserId,
        bool isAdmin = false,
        CancellationToken cancellationToken = default,
        Guid? confirmedChildProfileId = null) =>
        _unitOfWork.ExecuteInTransactionAsync(ct => SubmitApplicationCoreAsync(applicationId, new Caller(parentUserId, isAdmin), confirmedChildProfileId, ct), cancellationToken);

    private async Task<(SubmitApplicationResponse? Response, string? Error, int StatusCode)> SubmitApplicationCoreAsync(
        Guid applicationId,
        Caller parent,
        Guid? confirmedChildProfileId,
        CancellationToken cancellationToken = default)
    {
        await _consentsRepository.LockForParentAsync(applicationId, parent.UserId, cancellationToken);
        var application = await _applicationRepository.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, "Přihláška nenalezena.", 404);
        }

        var access = ResourceAccess.ForApplicationWrite(application, parent, "Nemáte oprávnění odeslat tuto přihlášku.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // Opětovné odeslání je možné jen z PendingCompletion (doplnění); odeslanou přihlášku ve stavu New nelze poslat znovu.
        var isResubmission = application.Status == ApplicationStatus.PendingCompletion;
        if (!isResubmission && (application.Status != ApplicationStatus.New || application.SubmittedAt is not null))
        {
            return (null, "Přihláška již byla odeslána.", 400);
        }

        var camp = application.Camp;
        if (camp is null || camp.DeletedAt is not null)
        {
            return (null, CampCancelledError(camp?.EventType ?? EventTypeLabelService.Neutral), 400);
        }

        // Doplnění vrácené přihlášky není nová registrace — jde i po uzavření přihlašování.
        if (!isResubmission && !camp.IsRegistrationOpen)
        {
            return (null, RegistrationClosedError(camp.EventType), 400);
        }

        if (!isResubmission)
        {
            var profile = await _profiles.CheckSubmissionAsync(application, confirmedChildProfileId, cancellationToken);
            if (profile.IsDenied) return (null, profile.Error, profile.StatusCode);
        }

        var consents = await _consentsRepository.GetByApplicationIdAsync(applicationId, cancellationToken);
        var policy = await _privacyPolicyRepository.GetByOrganizerIdAsync(camp.OrganizerId, cancellationToken);
        var texts = await _consentTextsRepository.GetByOrganizerIdAsync(camp.OrganizerId, cancellationToken);
        var definitions = await CampConsents.DefinitionsAsync(camp, policy, texts, _consentTextsRepository, cancellationToken);
        if (policy is null) return (null, ConsentsService.OrganizerPolicyMissingError, 400);
        if (definitions is null) return (null, ConsentsService.ConsentTextsMissingError, 400);
        if (CampConsents.SubmissionError(camp, consents, definitions, policy, texts) is { } consentError)
            return (null, consentError, 400);

        var completenessError = await _submissionValidator.ValidateAsync(application, cancellationToken);
        if (completenessError is not null)
        {
            return (null, completenessError, 400);
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        async Task RecordSubmissionAsync()
        {
            // A skipped, empty step still needs a submitted snapshot: later settings must not change approval.
            if (consents is null)
            {
                consents = new ApplicationConsents { Id = Guid.NewGuid(), ApplicationId = applicationId, CreatedAt = now };
                await _consentsRepository.AddAsync(consents, cancellationToken);
            }
            var previous = await ConsentHistory.SubmissionsAsync(consents, application, _privacyPolicyRepository, cancellationToken);
            ConsentHistory.Submit(consents, previous, definitions, parent.UserId, now);
        }

        var waitlisted = false;
        if (application.SubmittedAt is not null)
        {
            // Doplněná přihláška (PendingCompletion) se vrací pořadateli ke zpracování; místo v kapacitě už drží.
            // SubmittedAt zůstává první odeslání; zpráva k doplnění zůstává, aby pořadatel viděl, co žádal (B-100).
            application.Status = ApplicationStatus.New;
            await RecordSubmissionAsync();
            application.ResubmittedAt = now;
            application.UpdatedAt = now;
            await _applicationRepository.SaveChangesAsync(cancellationToken);
        }
        else
        {
            // První odeslání obsazuje místo nebo se zařadí na čekací listinu: kontrola kapacity, pořadí a zápis jsou jeden krok pod zámkem tábora. Kapacitu a nastavení
            // listiny čte z toho, co tábor říká po získání zámku, ne z entity načtené dřív (D-133). Na plném táboře s listinou se přihláška přijme jako náhradník, který
            // místo nedrží (D-128), a stejně tak, když je místo volné, ale čekají na ně náhradníci, jimž ho pořadatel nabídne (D-133); bez listiny se na plném táboře odmítne jako dřív.
            var isFull = false;
            await _campRepository.ExecuteWithCampLockAsync(camp.Id, async lockState =>
            {
                var freePlaces = lockState.Capacity - await _campRepository.CountOccupiedPlacesAsync(camp.Id, cancellationToken);
                var waitingWithoutOffer = lockState.AllowWaitlist ? await _campRepository.CountWaitingWithoutOfferAsync(camp.Id, cancellationToken) : 0;
                if (WaitlistRules.QueuesNewApplication(lockState.AllowWaitlist, freePlaces, waitingWithoutOffer))
                {
                    waitlisted = true;
                }
                else if (freePlaces <= 0)
                {
                    isFull = true;
                    return;
                }

                // The moment of the submission is taken under the lock, so the order of the submissions is the order in which the lock was granted: the place in the line
                // (computed from this time) is then the one the e-mail to the parent says, and no two parents are told the same one (D-133).
                now = _timeProvider.GetUtcNow().UtcDateTime;
                application.Status = waitlisted ? ApplicationStatus.Waitlisted : ApplicationStatus.New;
                application.DraftProfileId = null;
                await RecordSubmissionAsync();
                application.SubmittedAt = now;
                application.UpdatedAt = now;
                await _applicationRepository.SaveChangesAsync(cancellationToken);
            }, cancellationToken);

            if (isFull)
            {
                return (null, CapacityFullError(camp.EventType), 400);
            }
        }

        // Send confirmation email asynchronously via template renderer
        var campName = application.Camp?.Name ?? string.Empty;
        var templateCode = waitlisted ? WaitlistedTemplateCode : "application_confirmed";
        var fallbackSubject = waitlisted ? "Přihláška přijata mezi náhradníky" : "Přihláška přijata ke zpracování";
        var fallbackBody = waitlisted
            ? $"Vaše přihláška ({EmailHtml.Encode(campName)}) byla přijata mezi náhradníky. Všechna místa jsou zatím obsazená, nebo na volná čekají dřívější náhradníci; pořadatel Vám místo nabídne, jakmile bude moct."
            : $"Vaše přihláška ({EmailHtml.Encode(campName)}) byla přijata a čeká na schválení pořadatelem.";

        var childInfo = await _childInfoRepository.GetByApplicationIdAsync(applicationId, cancellationToken);
        var variables = new Dictionary<string, string>
        {
            ["campName"] = campName,
            ["childName"] = childInfo?.FirstName ?? string.Empty,
            ["childSurname"] = childInfo?.LastName ?? string.Empty,
            ["organizerName"] = application.Camp?.Organizer?.OrganizationName ?? string.Empty,
            ["organizerEmail"] = application.Camp?.Organizer?.ContactEmail ?? string.Empty,
            ["organizerPhone"] = application.Camp?.Organizer?.ContactPhone ?? string.Empty,
            ["applicationUrl"] = _emailTemplateRenderer.BuildOrganizerApplicationUrl(application.CampId, applicationId),
            ["parentApplicationUrl"] = _emailTemplateRenderer.BuildParentApplicationUrl(applicationId)
        };
        CampEmailVariables.AddTo(variables, application.Camp);
        if (waitlisted)
        {
            variables["waitlistPosition"] = (await WaitlistPositionsAsync(camp.Id, cancellationToken)).GetValueOrDefault(applicationId).ToString();
        }

        var (rendered, _, renderStatusCode) = await _emailTemplateRenderer.RenderAsync(
            templateCode, application.CampId, variables, cancellationToken);

        var identity = await _mailIdentityService.GetAsync(application.Camp, cancellationToken);
        var emailMessage = new EmailMessage
        {
            TemplateCode = templateCode,
            To = application.Parent?.Email ?? string.Empty,
            ToName = application.Parent?.Email ?? string.Empty,
            Subject = renderStatusCode == 200 && rendered != null ? rendered.Subject : fallbackSubject,
            Body = renderStatusCode == 200 && rendered != null ? rendered.Body : await _emailTemplateRenderer.AppendSignatureAsync(fallbackBody, application.CampId, cancellationToken),
            ReplyTo = identity.ReplyTo,
            ReplyToName = identity.ReplyToName,
            OrganizerId = identity.OrganizerId,
            CorrelationId = application.Id
        };

        // History entry only for an e-mail that was actually queued (domain#19).
        if (await _emailQueueService.PublishEmailAsync(emailMessage, cancellationToken))
        {
            await _applicationEmailLogRepository.AddAsync(SentEmailLog.Create(
                application.Id, emailMessage, ApplicationEmailType.System, _timeProvider.GetUtcNow().UtcDateTime, null), cancellationToken);
            await _applicationEmailLogRepository.SaveChangesAsync(cancellationToken);
        }

        var response = new SubmitApplicationResponse
        {
            ApplicationId = application.Id,
            CampId = application.CampId,
            Status = application.Status,
            SubmittedAt = application.SubmittedAt!.Value
        };

        return (response, null, 200);
    }

    private const string WaitlistedTemplateCode = "application_waitlisted";

    private const string InvalidTargetStatusError = ApplicationStatusTransitions.InvalidTargetMessage;
    private static string CapacityFullError(EventType eventType) =>
        $"Kapacita {EventTypeLabelService.GetName(eventType, CzechCase.Genitive)} je naplněna.";

    private static string RegistrationClosedError(EventType eventType) =>
        $"Přihlašování na {EventTypeLabelService.GetDemonstrativeName(eventType, CzechCase.Accusative)} není otevřeno.";

    private static string CampCancelledError(EventType eventType)
    {
        var suffix = EventTypeLabelService.GetPastParticipleSuffix(eventType);
        return $"{EventTypeLabelService.GetNameCapitalized(eventType, CzechCase.Nominative)} byl{suffix} zrušen{suffix}, přihlášku nelze odeslat.";
    }

    private static string ApplicationNotInCampError(EventType eventType) =>
        $"Přihláška nenalezena nebo nepatří k {EventTypeLabelService.GetDemonstrativeName(eventType, CzechCase.Dative)}.";
    private const string DraftStatusChangeError = "Přihláška ještě nebyla odeslána, nelze měnit její stav.";

    /// <summary>
    /// Přechody, které smí provést pořadatel (a admin) — jediný zdroj pravdy sdílí s frontendem
    /// (<see cref="Tabormat.Shared.ApplicationStatusTransitions"/>), aby UI nenabízelo akci, kterou server odmítne.
    /// </summary>
    private static bool CanOrganizerTransition(CampApplication application, ApplicationStatus to) =>
        Tabormat.Shared.ApplicationStatusTransitions.CanOrganizerTransition(application.Status, to, application.RejectedFromWaitlist);

    private static string InvalidTransitionError(ApplicationStatus from, ApplicationStatus to) =>
        $"Přihlášku ve stavu '{CzechLabels.ForApplicationStatus(from) ?? from.ToString()}' nelze změnit na '{CzechLabels.ForApplicationStatus(to) ?? to.ToString()}'.";

    /// <summary>The application takes a place (a submitted one that is New, waits for completion or is approved), so rejecting or cancelling it frees the place (D-128).</summary>
    private static bool HoldsPlace(ApplicationStatus status) =>
        status is ApplicationStatus.New or ApplicationStatus.PendingCompletion or ApplicationStatus.Approved;

    /// <summary>Zamítnutá (ani zrušená) přihláška místo nedrží — znovuotevření ho musí obsadit.</summary>
    private static bool ReoccupiesPlace(ApplicationStatus from, ApplicationStatus to) =>
        from == ApplicationStatus.Rejected &&
        to is ApplicationStatus.Approved or ApplicationStatus.PendingCompletion;

    /// <summary>
    /// The organizer's status change (single and bulk). "Čeká na doplnění" stores its message and time as the latest
    /// completion request (B-056, B-100): a request without a message replaces an older message with none, and the
    /// request stays through the parent's resubmission and the next decision.
    /// </summary>
    private void ApplyOrganizerStatus(
        CampApplication application, ApplicationStatus newStatus, string? rejectionReason, string? completionMessage)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        // An application rejected while it waited never held a place, so its reopening returns it to the line instead of deciding about the child (D-133); any other change clears it.
        application.RejectedFromWaitlist = newStatus == ApplicationStatus.Rejected && application.Status == ApplicationStatus.Waitlisted;
        application.RejectionReason = newStatus == ApplicationStatus.Rejected ? rejectionReason : null;
        if (newStatus == ApplicationStatus.PendingCompletion)
        {
            application.CompletionMessage = string.IsNullOrWhiteSpace(completionMessage) ? null : completionMessage.Trim();
            application.CompletionRequestedAt = now;
        }

        application.Status = newStatus;
        application.UpdatedAt = now;
    }

    /// <summary>The place in the line of every waiting application of the event, computed from the submission times (never stored; D-128), what is saved in this transaction included.</summary>
    private async Task<IReadOnlyDictionary<Guid, int>> WaitlistPositionsAsync(Guid campId, CancellationToken cancellationToken)
    {
        var line = await _applicationRepository.GetWaitlistSubmissionsAsync([campId], cancellationToken);
        return WaitlistRules.Positions(line.Select(s => (s.ApplicationId, s.SubmittedAt)));
    }

    private const string ApplicationCancelledInvoiceReason = "Přihláška byla zrušena.";
    private const string OwnerMustChangeStatusError = "Tuto změnu může provést pouze majitel organizace.";

    private static bool WouldCancelInvoice(Invoice invoice) =>
        invoice.Status != InvoiceStatus.Cancelled && !InvoicePaymentState.HasPayment(invoice);

    /// <summary>
    /// Stornuje neuhrazené faktury přihlášek, které ruší pořadatel (jednotlivě i hromadně), aby je job nepřevedl po
    /// splatnosti a rodič nedostával upomínky. Volá se před uložením zrušení — sdílený DbContext zapíše přihlášku
    /// i faktury najednou. Faktura s platbou (uhrazená i částečně uhrazená, D-053) zůstává (vrácení plateb je samostatný
    /// krok pořadatele). Zrušení rodičem fakturu nestornuje (viz <see cref="CancelApplicationAsync"/>).
    /// </summary>
    private async Task CancelUnpaidInvoicesAsync(List<Guid> applicationIds, CancellationToken cancellationToken)
    {
        if (applicationIds.Count == 0)
        {
            return;
        }

        var invoices = await _invoiceRepository.GetByApplicationIdsAsync(applicationIds, cancellationToken);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        foreach (var invoice in invoices.Where(WouldCancelInvoice))
        {
            invoice.Status = InvoiceStatus.Cancelled;
            invoice.CancelledAt = now;
            invoice.CancelReason = ApplicationCancelledInvoiceReason;
            invoice.UpdatedAt = now;
        }
    }

    /// <summary>The fallback body is sent as HTML: every interpolated value is encoded (B-002).</summary>
    private static (string? TemplateCode, string? FallbackSubject, string? FallbackBody) GetStatusEmail(
        ApplicationStatus newStatus, string campName, string? rejectionReason, string? completionMessage) => newStatus switch
    {
        ApplicationStatus.Approved => ("application_approved", "Přihláška schválena",
            $"Vaše přihláška ({EmailHtml.Encode(campName)}) byla schválena."),
        ApplicationStatus.Rejected => ("application_rejected", "Přihláška zamítnuta",
            $"Vaše přihláška ({EmailHtml.Encode(campName)}) byla zamítnuta. Důvod: {EmailHtml.Encode(rejectionReason)}"),
        ApplicationStatus.PendingCompletion => ("application_pending_completion", "Přihláška čeká na doplnění",
            string.IsNullOrWhiteSpace(completionMessage)
                ? $"Vaše přihláška ({EmailHtml.Encode(campName)}) vyžaduje doplnění – zkontrolujte požadované dokumenty."
                : $"Vaše přihláška ({EmailHtml.Encode(campName)}) vyžaduje doplnění. Zpráva od pořadatele: {EmailHtml.Encode(completionMessage)}"),
        ApplicationStatus.Cancelled => ("application_cancelled", "Přihláška zrušena",
            $"Vaše přihláška ({EmailHtml.Encode(campName)}) byla zrušena pořadatelem."),
        // Back on the waitlist (D-133): the same e-mail as after the submission, with the place in the line the application has again.
        ApplicationStatus.Waitlisted => (WaitlistedTemplateCode, "Přihláška vrácena mezi náhradníky",
            $"Vaše přihláška ({EmailHtml.Encode(campName)}) je znovu mezi náhradníky na původním pořadí; pořadatel Vám místo nabídne, jakmile bude moct."),
        _ => (null, null, null)
    };
    private const string MissingConsentsApprovalError = "Přihlášku nelze schválit: rodič neudělil všechny povinné souhlasy.";

    private async Task<bool> HasValidConsentsAsync(Guid applicationId, CancellationToken cancellationToken)
    {
        var consents = await _consentsRepository.GetByApplicationIdAsync(applicationId, cancellationToken);
        if (consents?.Evidence?.Submissions.LastOrDefault() is { } submitted)
        {
            if (!submitted.IsLegacy) return CampConsents.Satisfied(submitted.Answers);
            return submitted.Answers.Exists(a => a.Definition.Key == ConsentKeys.DataProcessing && a.Accepted)
                && submitted.Answers.Exists(a => a.Definition.Key == ConsentKeys.PrivacyPolicy && a.Accepted);
        }
        // No historical terms mode was stored. Never derive new duties from the event as it looks today.
        return consents is { Evidence: null, DataProcessingConsent: true, OrganizerPrivacyPolicyConsent: true };
    }

    // D-023: the business change and the e-mails it queues in the outbox (same DbContext) are committed in one
    // transaction - a failure in between leaves neither.
    public Task<(UpdateApplicationStatusResponse? Response, string? Error, int StatusCode)> UpdateApplicationStatusAsync(
        Guid applicationId,
        Guid organizerUserId,
        UpdateApplicationStatusRequest request,
        bool isAdmin = false,
        CancellationToken cancellationToken = default) =>
        _unitOfWork.ExecuteInTransactionAsync(ct => UpdateApplicationStatusCoreAsync(applicationId, organizerUserId, request, isAdmin, ct), cancellationToken);

    private async Task<(UpdateApplicationStatusResponse? Response, string? Error, int StatusCode)> UpdateApplicationStatusCoreAsync(
        Guid applicationId,
        Guid organizerUserId,
        UpdateApplicationStatusRequest request,
        bool isAdmin = false,
        CancellationToken cancellationToken = default)
    {
        // New is not a target: an application returns to New only by the parent's resubmission (or by accepting an offer of a place).
        // Waitlisted is a target for one case only: an application that was rejected while it waited goes back to the line (D-133); the transitions say so (ApplicationStatusTransitions),
        // every other application is refused below, and an application is put on the waitlist only by being submitted to an event that has no place for it (D-128)
        var newStatus = request.NewStatus;
        if (!Enum.IsDefined(newStatus) || newStatus is ApplicationStatus.New)
        {
            return (null, InvalidTargetStatusError, 400);
        }

        // Rejection reason is required when rejecting
        if (newStatus == ApplicationStatus.Rejected && string.IsNullOrWhiteSpace(request.RejectionReason))
        {
            return (null, "Důvod zamítnutí je povinný při zamítnutí přihlášky.", 400);
        }

        if (newStatus == ApplicationStatus.Cancelled)
        {
            // Serialize invoice creation with the authorization check and cancellation until this transaction commits.
            await _applicationRepository.LockForInvoiceChangesAsync([applicationId], cancellationToken: cancellationToken);
        }

        var application = await _applicationRepository.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, "Přihláška nenalezena.", 404);
        }

        // Authorization: check that the camp belongs to the current organizer
        var access = ResourceAccess.ForCampWork(application.Camp, new Caller(organizerUserId, isAdmin, _team), AccessIntent.Write, "Nemáte oprávnění změnit stav této přihlášky.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // Neodeslaný draft pořadatel nezpracovává (rodič k němu nedal souhlasy)
        if (application.SubmittedAt is null)
        {
            return (null, DraftStatusChangeError, 400);
        }

        if (!CanOrganizerTransition(application, newStatus))
        {
            return (null, InvalidTransitionError(application.Status, newStatus), 400);
        }

        // Approval checks the last submission, never the current editor or a later change of the event.
        if (newStatus == ApplicationStatus.Approved &&
            !await HasValidConsentsAsync(application.Id, cancellationToken))
        {
            return (null, MissingConsentsApprovalError, 400);
        }

        if (ReoccupiesPlace(application.Status, newStatus))
        {
            // Znovuotevřená zamítnutá přihláška obsazuje místo — stejně atomicky jako odeslání
            var isFull = false;
            await _campRepository.ExecuteWithCampLockAsync(application.CampId, async lockState =>
            {
                var occupiedPlaces = await _campRepository.CountOccupiedPlacesAsync(application.CampId, cancellationToken);
                if (occupiedPlaces >= lockState.Capacity)
                {
                    isFull = true;
                    return;
                }

                ApplyOrganizerStatus(application, newStatus, request.RejectionReason, request.CompletionMessage);
                await _applicationRepository.SaveChangesAsync(cancellationToken);
            }, cancellationToken);

            if (isFull)
            {
                return (null, CapacityFullError(application.Camp.EventType), 400);
            }
        }
        else
        {
            if (newStatus == ApplicationStatus.Cancelled)
            {
                // A leader never mutates invoices, even if one appears after this check.
                if (ResourceAccess.ForCamp(application.Camp, new Caller(organizerUserId, isAdmin, _team), AccessIntent.Write).IsDenied)
                {
                    var invoices = await _invoiceRepository.GetByApplicationIdsAsync([application.Id], cancellationToken);
                    if (invoices.Any(WouldCancelInvoice))
                    {
                        return (null, OwnerMustChangeStatusError, 403);
                    }
                }
                else
                {
                    await CancelUnpaidInvoicesAsync([application.Id], cancellationToken);
                }
            }

            // A waiting application that leaves the list takes its open offer with it; a place freed (held by the application or by the offer) is told to the organizer.
            var previousStatus = application.Status;
            var leaves = newStatus is ApplicationStatus.Rejected or ApplicationStatus.Cancelled;
            var withdrawnOffers = leaves && previousStatus == ApplicationStatus.Waitlisted
                ? await _waitlistService.CancelOpenOffersAsync([application.Id], cancellationToken)
                : 0;

            ApplyOrganizerStatus(application, newStatus, request.RejectionReason, request.CompletionMessage);
            await _applicationRepository.SaveChangesAsync(cancellationToken);

            if (leaves && (HoldsPlace(previousStatus) || withdrawnOffers > 0))
            {
                await _waitlistService.NotifyFreePlaceAsync(application.CampId, cancellationToken);
            }
        }

        // Send email based on the new status via template renderer
        var statusCampName = application.Camp?.Name ?? string.Empty;
        var parentEmail = application.Parent?.Email ?? string.Empty;

        var (templateCode, fallbackSubject, fallbackBody) =
            GetStatusEmail(newStatus, statusCampName, request.RejectionReason, request.CompletionMessage);

        if (templateCode is not null)
        {
            var completionMessage = string.IsNullOrWhiteSpace(request.CompletionMessage)
                ? "Vaše přihláška vyžaduje doplnění – zkontrolujte požadované dokumenty."
                : request.CompletionMessage;

            var statusChildInfo = await _childInfoRepository.GetByApplicationIdAsync(applicationId, cancellationToken);
            var statusVariables = new Dictionary<string, string>
            {
                ["campName"] = statusCampName,
                ["childName"] = statusChildInfo?.FirstName ?? string.Empty,
                ["childSurname"] = statusChildInfo?.LastName ?? string.Empty,
                ["organizerName"] = application.Camp?.Organizer?.OrganizationName ?? string.Empty,
                ["organizerEmail"] = application.Camp?.Organizer?.ContactEmail ?? string.Empty,
                ["organizerPhone"] = application.Camp?.Organizer?.ContactPhone ?? string.Empty,
                ["rejectionReason"] = request.RejectionReason ?? string.Empty,
                ["completionMessage"] = completionMessage,
                ["applicationUrl"] = _emailTemplateRenderer.BuildOrganizerApplicationUrl(application.CampId, applicationId),
                ["parentApplicationUrl"] = _emailTemplateRenderer.BuildParentApplicationUrl(applicationId)
            };
            CampEmailVariables.AddTo(statusVariables, application.Camp);
            if (newStatus == ApplicationStatus.Waitlisted)
            {
                statusVariables["waitlistPosition"] = (await WaitlistPositionsAsync(application.CampId, cancellationToken)).GetValueOrDefault(applicationId).ToString();
            }

            var (statusRendered, _, statusRenderCode) = await _emailTemplateRenderer.RenderAsync(
                templateCode, application.CampId, statusVariables, cancellationToken);

            var identity = await _mailIdentityService.GetAsync(application.Camp, cancellationToken);
            var emailMessage = new EmailMessage
            {
                TemplateCode = templateCode,
                To = parentEmail,
                ToName = parentEmail,
                Subject = statusRenderCode == 200 && statusRendered != null ? statusRendered.Subject : fallbackSubject!,
                Body = statusRenderCode == 200 && statusRendered != null ? statusRendered.Body : await _emailTemplateRenderer.AppendSignatureAsync(fallbackBody!, application.CampId, cancellationToken),
                ReplyTo = identity.ReplyTo,
                ReplyToName = identity.ReplyToName,
                OrganizerId = identity.OrganizerId,
                CorrelationId = application.Id
            };

            // History entry only for an e-mail that was actually queued (domain#19).
            if (await _emailQueueService.PublishEmailAsync(emailMessage, cancellationToken))
            {
                await _applicationEmailLogRepository.AddAsync(SentEmailLog.Create(
                    application.Id, emailMessage, ApplicationEmailType.System, _timeProvider.GetUtcNow().UtcDateTime, organizerUserId), cancellationToken);
                await _applicationEmailLogRepository.SaveChangesAsync(cancellationToken);
            }
        }

        var response = new UpdateApplicationStatusResponse
        {
            ApplicationId = application.Id,
            CampId = application.CampId,
            Status = application.Status,
            RejectionReason = application.RejectionReason,
            UpdatedAt = application.UpdatedAt
        };

        return (response, null, 200);
    }

    // D-023: the business change and the e-mails it queues in the outbox (same DbContext) are committed in one
    // transaction - a failure in between leaves neither.
    public Task<(CancelApplicationResponse? Response, string? Error, int StatusCode)> CancelApplicationAsync(
        Guid applicationId,
        Guid parentUserId,
        bool isAdmin = false,
        CancellationToken cancellationToken = default) =>
        _unitOfWork.ExecuteInTransactionAsync(ct => CancelApplicationCoreAsync(applicationId, new Caller(parentUserId, isAdmin), ct), cancellationToken);

    private async Task<(CancelApplicationResponse? Response, string? Error, int StatusCode)> CancelApplicationCoreAsync(
        Guid applicationId,
        Caller parent,
        CancellationToken cancellationToken = default)
    {
        var application = await _applicationRepository.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, "Přihláška nenalezena.", 404);
        }

        var access = ResourceAccess.ForApplicationWrite(application, parent, "Nemáte oprávnění zrušit tuto přihlášku.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        if (application.Status == ApplicationStatus.Cancelled)
        {
            return (null, "Přihláška je již zrušena.", 400);
        }

        // Zamítnutá přihláška je pro rodiče uzavřená; zrušit lze rozpracovanou, čekající i schválenou (odhlášení dítěte)
        if (application.Status == ApplicationStatus.Rejected)
        {
            return (null, "Zamítnutou přihlášku nelze zrušit.", 400);
        }

        // A waiting application takes its open offer with it (D-129); a place the application or the offer held is told to the organizer once it is saved.
        var heldAPlace = application.SubmittedAt is not null && HoldsPlace(application.Status);
        var withdrawnOffers = application.Status == ApplicationStatus.Waitlisted
            ? await _waitlistService.CancelOpenOffersAsync([application.Id], cancellationToken)
            : 0;

        application.Status = ApplicationStatus.Cancelled;
        application.UpdatedAt = _timeProvider.GetUtcNow().UtcDateTime;

        // The invoice is left as it is: parents pay by bank transfer and the organizer records the payment later, so
        // a transfer sent before the cancellation must stay recordable (and refundable). The organizer decides —
        // record and refund, or cancel the invoice; the overdue job skips invoices of cancelled applications.
        var activeInvoice = await _invoiceRepository.GetActiveByApplicationIdAsync(applicationId, cancellationToken);

        await _applicationRepository.SaveChangesAsync(cancellationToken);

        if (heldAPlace || withdrawnOffers > 0)
        {
            await _waitlistService.NotifyFreePlaceAsync(application.CampId, cancellationToken);
        }

        if (activeInvoice is not null)
        {
            await NotifyOrganizerAboutCancelledInvoiceAsync(application, activeInvoice, cancellationToken);
        }

        // Send cancellation email via template renderer
        var cancelCampName = application.Camp?.Name ?? string.Empty;
        var cancelFallbackSubject = "Přihláška zrušena";
        var cancelFallbackBody = $"Vaše přihláška ({EmailHtml.Encode(cancelCampName)}) byla zrušena.";

        var cancelChildInfo = await _childInfoRepository.GetByApplicationIdAsync(applicationId, cancellationToken);
        var cancelVariables = new Dictionary<string, string>
        {
            ["campName"] = cancelCampName,
            ["childName"] = cancelChildInfo?.FirstName ?? string.Empty,
            ["childSurname"] = cancelChildInfo?.LastName ?? string.Empty,
            ["organizerName"] = application.Camp?.Organizer?.OrganizationName ?? string.Empty,
            ["organizerEmail"] = application.Camp?.Organizer?.ContactEmail ?? string.Empty,
            ["organizerPhone"] = application.Camp?.Organizer?.ContactPhone ?? string.Empty,
            ["applicationUrl"] = _emailTemplateRenderer.BuildOrganizerApplicationUrl(application.CampId, applicationId),
            ["parentApplicationUrl"] = _emailTemplateRenderer.BuildParentApplicationUrl(applicationId)
        };

        var (cancelRendered, _, cancelRenderCode) = await _emailTemplateRenderer.RenderAsync(
            "application_cancelled", application.CampId, cancelVariables, cancellationToken);

        var identity = await _mailIdentityService.GetAsync(application.Camp, cancellationToken);
        var emailMessage = new EmailMessage
        {
            TemplateCode = "application_cancelled",
            To = application.Parent?.Email ?? string.Empty,
            ToName = application.Parent?.Email ?? string.Empty,
            Subject = cancelRenderCode == 200 && cancelRendered != null ? cancelRendered.Subject : cancelFallbackSubject,
            Body = cancelRenderCode == 200 && cancelRendered != null ? cancelRendered.Body : await _emailTemplateRenderer.AppendSignatureAsync(cancelFallbackBody, application.CampId, cancellationToken),
            ReplyTo = identity.ReplyTo,
            ReplyToName = identity.ReplyToName,
            OrganizerId = identity.OrganizerId,
            CorrelationId = application.Id
        };

        // History entry only for an e-mail that was actually queued (domain#19).
        if (await _emailQueueService.PublishEmailAsync(emailMessage, cancellationToken))
        {
            await _applicationEmailLogRepository.AddAsync(SentEmailLog.Create(
                application.Id, emailMessage, ApplicationEmailType.System, _timeProvider.GetUtcNow().UtcDateTime, null), cancellationToken);
            await _applicationEmailLogRepository.SaveChangesAsync(cancellationToken);
        }

        var response = new CancelApplicationResponse
        {
            ApplicationId = application.Id,
            CampId = application.CampId,
            Status = application.Status,
            UpdatedAt = application.UpdatedAt
        };

        return (response, null, 200);
    }

    // D-023: the business change and the e-mails it queues in the outbox (same DbContext) are committed in one
    // transaction - a failure in between leaves neither.
    public Task<(BulkStatusChangeResponse? Response, string? Error, int StatusCode)> BulkChangeStatusAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        BulkStatusChangeRequest request,
        CancellationToken cancellationToken = default) =>
        _unitOfWork.ExecuteInTransactionAsync(ct => BulkChangeStatusCoreAsync(campId, userId, isAdmin, request, ct), cancellationToken);

    private async Task<(BulkStatusChangeResponse? Response, string? Error, int StatusCode)> BulkChangeStatusCoreAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        BulkStatusChangeRequest request,
        CancellationToken cancellationToken = default)
    {
        // New is not a target (see the single change); Waitlisted only for the applications that were rejected while they waited (D-133), the rest fails per item
        var newStatus = request.NewStatus;
        if (!Enum.IsDefined(newStatus) || newStatus is ApplicationStatus.New)
        {
            return (null, InvalidTargetStatusError, 400);
        }

        // Rejection reason is required when rejecting
        if (newStatus == ApplicationStatus.Rejected && string.IsNullOrWhiteSpace(request.RejectionReason))
        {
            return (null, "Důvod zamítnutí je povinný při zamítnutí přihlášky.", 400);
        }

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

        if (newStatus == ApplicationStatus.Cancelled)
        {
            await _applicationRepository.LockForInvoiceChangesAsync(request.ApplicationIds, campId, cancellationToken);
        }

        // Fetch all requested applications that belong to this camp
        var applications = await _applicationRepository.GetByIdsAndCampIdAsync(
            request.ApplicationIds, campId, cancellationToken);

        var canCancelInvoices = !ResourceAccess.ForCamp(camp, new Caller(userId, isAdmin, _team), AccessIntent.Write).IsDenied;
        var invoiceRestrictedApplications = new HashSet<Guid>();
        if (newStatus == ApplicationStatus.Cancelled && !canCancelInvoices && applications.Count > 0)
        {
            var invoices = await _invoiceRepository.GetByApplicationIdsAsync(applications.Select(a => a.Id).ToList(), cancellationToken);
            invoiceRestrictedApplications = invoices.Where(WouldCancelInvoice).Select(i => i.ApplicationId).ToHashSet();
        }

        var foundIds = applications.Select(a => a.Id).ToHashSet();
        var results = new List<BulkStatusChangeItemResult>();

        // Report not-found applications
        foreach (var requestedId in request.ApplicationIds)
        {
            if (!foundIds.Contains(requestedId))
            {
                results.Add(new BulkStatusChangeItemResult
                {
                    ApplicationId = requestedId,
                    Success = false,
                    Error = ApplicationNotInCampError(camp.EventType)
                });
            }
        }

        // Process found applications; reopening rejected applications takes places, so the whole batch then runs
        // under the camp lock and fills at most the free capacity
        // Rejecting or cancelling frees the places the applications held; a waiting one that leaves the list takes its open offer with it (D-128, D-129).
        var leaves = newStatus is ApplicationStatus.Rejected or ApplicationStatus.Cancelled;
        var freedPlaces = 0;
        var leftTheWaitlist = new List<Guid>();

        async Task ApplyBatchAsync(CampLockState? lockState)
        {
            int? freePlaces = null;
            foreach (var application in applications)
            {
                string? itemError = null;
                if (application.SubmittedAt is null)
                {
                    itemError = DraftStatusChangeError;
                }
                else if (application.Status == newStatus && newStatus != ApplicationStatus.PendingCompletion)
                {
                    // Nothing to change (and no e-mail to send again): reported as skipped, not as a failure (O16).
                    // „Čeká na doplnění“ stays a valid repeat: it asks the parent again with a new message.
                    results.Add(new BulkStatusChangeItemResult
                    {
                        ApplicationId = application.Id,
                        Success = false,
                        Skipped = true,
                        Error = $"Přihláška už je ve stavu „{CzechLabels.ForApplicationStatus(newStatus) ?? newStatus.ToString()}“."
                    });
                    continue;
                }
                else if (!CanOrganizerTransition(application, newStatus))
                {
                    itemError = InvalidTransitionError(application.Status, newStatus);
                }
                else if (newStatus == ApplicationStatus.Approved &&
                         !await HasValidConsentsAsync(application.Id, cancellationToken))
                {
                    itemError = MissingConsentsApprovalError;
                }
                else if (invoiceRestrictedApplications.Contains(application.Id))
                {
                    itemError = OwnerMustChangeStatusError;
                }
                else if (ReoccupiesPlace(application.Status, newStatus))
                {
                    // Under the lock (a batch that reopens runs under it): the capacity of the moment of the lock, not of the event loaded before it (D-133).
                    freePlaces ??= (lockState?.Capacity ?? camp.Capacity) - await _campRepository.CountOccupiedPlacesAsync(campId, cancellationToken);
                    if (freePlaces <= 0)
                    {
                        itemError = CapacityFullError(camp.EventType);
                    }
                    else
                    {
                        freePlaces--;
                    }
                }

                if (itemError is not null)
                {
                    results.Add(new BulkStatusChangeItemResult
                    {
                        ApplicationId = application.Id,
                        Success = false,
                        Error = itemError
                    });
                    continue;
                }

                if (leaves && HoldsPlace(application.Status))
                {
                    freedPlaces++;
                }
                else if (leaves && application.Status == ApplicationStatus.Waitlisted)
                {
                    leftTheWaitlist.Add(application.Id);
                }

                ApplyOrganizerStatus(application, newStatus, request.RejectionReason, request.CompletionMessage);
                results.Add(new BulkStatusChangeItemResult
                {
                    ApplicationId = application.Id,
                    Success = true,
                    NewStatus = newStatus
                });
            }

            if (results.Any(r => r.Success))
            {
                if (newStatus == ApplicationStatus.Cancelled && canCancelInvoices)
                {
                    await CancelUnpaidInvoicesAsync(
                        results.Where(r => r.Success).Select(r => r.ApplicationId).ToList(), cancellationToken);
                }

                if (leftTheWaitlist.Count > 0)
                {
                    freedPlaces += await _waitlistService.CancelOpenOffersAsync(leftTheWaitlist, cancellationToken);
                }

                await _applicationRepository.SaveChangesAsync(cancellationToken);
            }
        }

        if (applications.Any(a => ReoccupiesPlace(a.Status, newStatus)))
        {
            await _campRepository.ExecuteWithCampLockAsync(campId, lockState => ApplyBatchAsync(lockState), cancellationToken);
        }
        else
        {
            await ApplyBatchAsync(null);
        }

        var successCount = results.Count(r => r.Success);
        if (freedPlaces > 0)
        {
            // One message for the whole batch, not one for each place.
            await _waitlistService.NotifyFreePlaceAsync(campId, cancellationToken);
        }

        if (successCount > 0)
        {
            // Send email notifications for successfully changed applications
            var successfulApplications = applications
                .Where(a => results.Any(r => r.ApplicationId == a.Id && r.Success))
                .ToList();

            var (bulkTemplateCode, bulkFallbackSubject, bulkFallbackBody) =
                GetStatusEmail(newStatus, camp.Name, request.RejectionReason, request.CompletionMessage);

            if (bulkTemplateCode is not null)
            {
                var bulkCompletionMessage = string.IsNullOrWhiteSpace(request.CompletionMessage)
                    ? "Vaše přihláška vyžaduje doplnění – zkontrolujte požadované dokumenty."
                    : request.CompletionMessage;

                var bulkPositions = newStatus == ApplicationStatus.Waitlisted
                    ? await WaitlistPositionsAsync(campId, cancellationToken)
                    : new Dictionary<Guid, int>();
                foreach (var application in successfulApplications)
                {
                    var parentEmail = application.Parent?.Email ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(parentEmail))
                        continue;

                    var bulkChildInfo = await _childInfoRepository.GetByApplicationIdAsync(application.Id, cancellationToken);
                    var bulkVariables = new Dictionary<string, string>
                    {
                        ["campName"] = camp.Name,
                        ["childName"] = bulkChildInfo?.FirstName ?? string.Empty,
                        ["childSurname"] = bulkChildInfo?.LastName ?? string.Empty,
                        ["organizerName"] = camp.Organizer?.OrganizationName ?? string.Empty,
                        ["organizerEmail"] = camp.Organizer?.ContactEmail ?? string.Empty,
                        ["organizerPhone"] = camp.Organizer?.ContactPhone ?? string.Empty,
                        ["rejectionReason"] = request.RejectionReason ?? string.Empty,
                        ["completionMessage"] = bulkCompletionMessage,
                        ["applicationUrl"] = _emailTemplateRenderer.BuildOrganizerApplicationUrl(campId, application.Id),
                        ["parentApplicationUrl"] = _emailTemplateRenderer.BuildParentApplicationUrl(application.Id)
                    };
                    CampEmailVariables.AddTo(bulkVariables, camp);
                    if (newStatus == ApplicationStatus.Waitlisted)
                    {
                        bulkVariables["waitlistPosition"] = bulkPositions.GetValueOrDefault(application.Id).ToString();
                    }

                    var (bulkRendered, _, bulkRenderCode) = await _emailTemplateRenderer.RenderAsync(
                        bulkTemplateCode, campId, bulkVariables, cancellationToken);

                    var identity = await _mailIdentityService.GetAsync(camp, cancellationToken);
                    var emailMessage = new EmailMessage
                    {
                        TemplateCode = bulkTemplateCode,
                        To = parentEmail,
                        ToName = parentEmail,
                        Subject = bulkRenderCode == 200 && bulkRendered != null ? bulkRendered.Subject : bulkFallbackSubject!,
                        Body = bulkRenderCode == 200 && bulkRendered != null ? bulkRendered.Body : await _emailTemplateRenderer.AppendSignatureAsync(bulkFallbackBody!, campId, cancellationToken),
                        ReplyTo = identity.ReplyTo,
                        ReplyToName = identity.ReplyToName,
                        OrganizerId = identity.OrganizerId,
                        CorrelationId = application.Id
                    };

                    // History entry only for an e-mail that was actually queued (domain#19).
                    if (!await _emailQueueService.PublishEmailAsync(emailMessage, cancellationToken))
                        continue;

                    await _applicationEmailLogRepository.AddAsync(SentEmailLog.Create(
                        application.Id, emailMessage, ApplicationEmailType.System, _timeProvider.GetUtcNow().UtcDateTime, userId), cancellationToken);
                    await _applicationEmailLogRepository.SaveChangesAsync(cancellationToken);
                }
            }
        }

        var response = new BulkStatusChangeResponse
        {
            TotalRequested = request.ApplicationIds.Count,
            SuccessCount = successCount,
            FailureCount = results.Count(r => !r.Success && !r.Skipped),
            SkippedCount = results.Count(r => r.Skipped),
            Results = results
        };

        return (response, null, 200);
    }

    /// <summary>
    /// Tells the organizer that a parent cancelled an invoiced application: an unpaid invoice stays active (a transfer
    /// may already be on its way; the organizer records it or cancels the invoice), a paid one may need a refund.
    /// Without a contact e-mail the organizer sees it only in the app.
    /// </summary>
    private async Task NotifyOrganizerAboutCancelledInvoiceAsync(
        CampApplication application, Invoice invoice, CancellationToken cancellationToken)
    {
        var organizerEmail = application.Camp?.Organizer?.ContactEmail;
        if (string.IsNullOrWhiteSpace(organizerEmail))
        {
            return;
        }

        // The body is sent as HTML: every interpolated value (the child's name is entered by the parent) is encoded.
        static string Html(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

        var campName = application.Camp?.Name ?? string.Empty;
        var childInfo = await _childInfoRepository.GetByApplicationIdAsync(application.Id, cancellationToken);
        var whose = childInfo is null ? string.Empty : $" dítěte {Html(childInfo.FirstName)} {Html(childInfo.LastName)}";
        var invoiceNumber = Html(invoice.InvoiceNumber);
        var invoiceNote = invoice.Status == InvoiceStatus.Paid
            ? $"Faktura {invoiceNumber} je uhrazená. Pokud má rodič nárok na vrácení platby, zaznamenejte vrácení v detailu faktury."
            : InvoicePaymentState.HasPayment(invoice)
                ? $"Faktura {invoiceNumber} je částečně uhrazená ({CzechFormat.Money(invoice.PaidAmount, invoice.Currency)} " +
                  $"z {CzechFormat.Money(invoice.Amount, invoice.Currency)}) a zůstává platná. Pokud má rodič nárok na vrácení, " +
                  "zaznamenejte vrácení plateb v detailu faktury."
                : $"Faktura {invoiceNumber} zatím není uhrazená a zůstává platná. Pokud platba už dorazila, zaznamenejte ji " +
                  "a případně vraťte; jinak fakturu v detailu stornujte.";

        await _emailQueueService.PublishEmailAsync(new EmailMessage
        {
            TemplateCode = "application_cancelled_organizer",
            NoticeToOrganizerId = application.Camp?.OrganizerId,
            To = organizerEmail,
            ToName = application.Camp?.Organizer?.OrganizationName ?? organizerEmail,
            Subject = $"Rodič zrušil přihlášku – {campName}",
            Body = $"Rodič zrušil přihlášku{whose} ({Html(campName)}). {invoiceNote} " +
                   $"Detail přihlášky: {_emailTemplateRenderer.BuildOrganizerApplicationUrl(application.CampId, application.Id)}",
            CorrelationId = application.Id
        }, cancellationToken);
    }
}
