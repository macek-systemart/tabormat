using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

public class ConsentsService : IConsentsService
{
    private readonly TeamAccess? _team;
    public const string OrganizerPolicyMissingError = "Pořadatel nemá zveřejněné zásady ochrany osobních údajů.";

    public const string OrganizerPolicyChangedError =
        "Zásady ochrany osobních údajů pořadatele se mezitím změnily. Načtěte stránku znovu a potvrďte souhlas s jejich aktuálním zněním.";

    public const string ConsentTextsMissingError = "Pořadatel zatím nevyplnil texty souhlasů, přihlášku proto nelze odeslat.";

    public const string ConsentTextsChangedError =
        "Texty souhlasů pořadatele se mezitím změnily. Načtěte stránku znovu a potvrďte souhlasy v aktuálním znění.";

    /// <summary>Evidence predating the event-specific sets can only cover the original built-in wording.</summary>
    public static string? CurrentWordingError(ApplicationConsents consents, OrganizerPrivacyPolicy? policy, OrganizerConsentTexts? texts)
    {
        if (policy is null)
            return OrganizerPolicyMissingError;
        if (consents.OrganizerPrivacyPolicyVersion != policy.Version)
            return OrganizerPolicyChangedError;
        if (!CampConsents.HasWording(null, texts))
            return ConsentTextsMissingError;
        return consents.DataProcessingConsentVersion != texts!.DataProcessingVersion
            || consents.OrganizerPrivacyPolicyConsentTextVersion != texts.PrivacyPolicyConsentVersion
            || consents.DataProcessingConsentText != texts.DataProcessingText
            || consents.OrganizerPrivacyPolicyConsentText != texts.PrivacyPolicyConsentText
            ? ConsentTextsChangedError
            : null;
    }

    private readonly IApplicationRepository _applicationRepository;
    private readonly IApplicationConsentsRepository _consentsRepository;
    private readonly IOrganizerPrivacyPolicyRepository _privacyPolicyRepository;
    private readonly IOrganizerConsentTextsRepository _consentTextsRepository;
    private readonly TimeProvider _timeProvider;
    private readonly IUnitOfWork _unitOfWork;

    public ConsentsService(
        IApplicationRepository applicationRepository,
        IApplicationConsentsRepository consentsRepository,
        IOrganizerPrivacyPolicyRepository privacyPolicyRepository,
        IOrganizerConsentTextsRepository consentTextsRepository,
        TimeProvider timeProvider,
        IUnitOfWork unitOfWork,
        TeamAccess? team = null)
    {
        _team = team;
        _applicationRepository = applicationRepository;
        _consentsRepository = consentsRepository;
        _privacyPolicyRepository = privacyPolicyRepository;
        _consentTextsRepository = consentTextsRepository;
        _timeProvider = timeProvider;
        _unitOfWork = unitOfWork;
    }

    public async Task<(GetConsentsResponse? Response, string? Error, int StatusCode)> GetConsentsAsync(
        Guid applicationId,
        Guid userId,
        string userRole,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        var application = await _applicationRepository.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, "Přihláška nenalezena.", 404);
        }

        // Neodeslaný draft vidí jen rodič (a admin); pořadateli neexistuje
        var access = ResourceAccess.ForApplicationRead(application, new Caller(userId, isAdmin, _team), "Nemáte oprávnění zobrazit tuto přihlášku.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var consents = await _consentsRepository.GetByApplicationIdAsync(applicationId, cancellationToken);

        var response = new GetConsentsResponse
        {
            Id = consents?.Id ?? Guid.Empty,
            ApplicationId = applicationId,
            CampTermsSnapshot = consents?.CampTermsSnapshot,
            ConsentFingerprint = consents?.Evidence is { } evidence ? CampConsents.Fingerprint(application.CampId, evidence.Answers.Select(a => a.Definition)) : null,
            Answers = consents?.Evidence?.Answers ?? [],
            Submissions = await ConsentHistory.SubmissionsAsync(consents, application, _privacyPolicyRepository, cancellationToken),
            DataProcessingConsent = consents?.DataProcessingConsent ?? false,
            CampTermsConsent = consents?.CampTermsConsent ?? false,
            ParentNote = consents?.ParentNote,
            DataProcessingConsentAt = consents?.DataProcessingConsentAt,
            CampTermsConsentAt = consents?.CampTermsConsentAt,
            OrganizerPrivacyPolicyConsent = consents?.OrganizerPrivacyPolicyConsent ?? false,
            OrganizerPrivacyPolicyConsentAt = consents?.OrganizerPrivacyPolicyConsentAt,
            OrganizerPrivacyPolicyVersion = consents?.OrganizerPrivacyPolicyVersion ?? 0,
            DataProcessingConsentVersion = consents?.DataProcessingConsentVersion ?? 0,
            DataProcessingConsentText = consents?.DataProcessingConsentText,
            OrganizerPrivacyPolicyConsentTextVersion = consents?.OrganizerPrivacyPolicyConsentTextVersion ?? 0,
            OrganizerPrivacyPolicyConsentText = consents?.OrganizerPrivacyPolicyConsentText
        };

        return (response, null, 200);
    }

    public Task<(UpsertConsentsResponse? Response, string? Error, int StatusCode)> UpsertConsentsAsync(
        Guid applicationId,
        Guid parentUserId,
        UpsertConsentsRequest request,
        bool isAdmin = false,
        CancellationToken cancellationToken = default) =>
        _unitOfWork.ExecuteInTransactionAsync(ct => UpsertCoreAsync(applicationId, parentUserId, request, isAdmin, ct), cancellationToken);

    private async Task<(UpsertConsentsResponse? Response, string? Error, int StatusCode)> UpsertCoreAsync(
        Guid applicationId, Guid parentUserId, UpsertConsentsRequest request, bool isAdmin, CancellationToken cancellationToken)
    {
        await _consentsRepository.LockForParentAsync(applicationId, parentUserId, cancellationToken);
        var application = await _applicationRepository.GetByIdWithCampAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, "Přihláška nenalezena.", 404);
        }

        // Ownership check - parent must own the application
        var access = ResourceAccess.ForApplicationWrite(application, new Caller(parentUserId, isAdmin), "Nemáte oprávnění upravovat tuto přihlášku.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // The consents are given before sending and again when the organizer returns the application for completion; a sent application keeps the ones it was sent with (D-143).
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        if (ParentEditWindow.ModeOf(application, application.Camp, nowUtc) != ApplicationEditMode.Full)
        {
            return (null, "Souhlasy lze upravovat pouze u rozepsané přihlášky nebo u přihlášky, kterou pořadatel vrátil k doplnění.", 400);
        }

        // The note of the parent: where the event does not ask for it, the one in the request is ignored and one from before stays.
        var modes = application.FieldModes();
        var asksForNote = !modes.IsHidden(ApplicationFieldCatalog.ParentNote);
        if (asksForNote && request.ParentNote != null && request.ParentNote.Trim().Length > 1000)
        {
            return (null, "Pole 'ParentNote' může mít maximálně 1000 znaků.", 400);
        }

        if (modes.IsRequired(ApplicationFieldCatalog.ParentNote) && string.IsNullOrWhiteSpace(request.ParentNote))
        {
            return (null, ApplicationFieldRules.MissingMessage(ApplicationFieldCatalog.ParentNote), 400);
        }

        var camp = application.Camp;
        var policy = await _privacyPolicyRepository.GetByOrganizerIdAsync(camp.OrganizerId, cancellationToken);
        var texts = await _consentTextsRepository.GetByOrganizerIdAsync(camp.OrganizerId, cancellationToken);
        var definitions = await CampConsents.DefinitionsAsync(camp, policy, texts, _consentTextsRepository, cancellationToken);
        if (definitions is null)
        {
            // A withdrawal or a note can still be saved when the organizer has not published the wording. It cannot grant anything.
            if (request.DataProcessingConsent || request.OrganizerPrivacyPolicyConsent || request.CampTermsConsent || request.CustomAnswers is not { Count: 0 })
                return (null, policy is null ? OrganizerPolicyMissingError : ConsentTextsMissingError, 400);
        }
        else if (CampConsents.RequestError(request, camp.Id, definitions) is { } error)
        {
            return (null, error, 400);
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;

        // Get or create ApplicationConsents
        var consents = await _consentsRepository.GetByApplicationIdAsync(applicationId, cancellationToken);
        if (consents is null)
        {
            consents = new ApplicationConsents
            {
                Id = Guid.NewGuid(),
                ApplicationId = applicationId,
                CreatedAt = now
            };
            await _consentsRepository.AddAsync(consents, cancellationToken);
        }

        var previous = await ConsentHistory.SubmissionsAsync(consents, application, _privacyPolicyRepository, cancellationToken);
        ConsentHistory.SaveDraft(consents, previous, request, definitions ?? [], now);
        if (asksForNote)
        {
            consents.ParentNote = request.ParentNote?.Trim();
        }

        consents.UpdatedAt = now;

        await _consentsRepository.SaveChangesAsync(cancellationToken);

        // Build response
        var response = new UpsertConsentsResponse
        {
            Id = consents.Id,
            ApplicationId = consents.ApplicationId,
            ConsentFingerprint = definitions is null ? null : CampConsents.Fingerprint(camp.Id, definitions),
            Answers = consents.Evidence!.Answers,
            DataProcessingConsent = consents.DataProcessingConsent,
            CampTermsConsent = consents.CampTermsConsent,
            ParentNote = consents.ParentNote,
            DataProcessingConsentAt = consents.DataProcessingConsentAt,
            CampTermsConsentAt = consents.CampTermsConsentAt,
            OrganizerPrivacyPolicyConsent = consents.OrganizerPrivacyPolicyConsent,
            OrganizerPrivacyPolicyConsentAt = consents.OrganizerPrivacyPolicyConsentAt,
            OrganizerPrivacyPolicyVersion = consents.OrganizerPrivacyPolicyVersion,
            DataProcessingConsentVersion = consents.DataProcessingConsentVersion,
            DataProcessingConsentText = consents.DataProcessingConsentText,
            OrganizerPrivacyPolicyConsentTextVersion = consents.OrganizerPrivacyPolicyConsentTextVersion,
            OrganizerPrivacyPolicyConsentText = consents.OrganizerPrivacyPolicyConsentText,
            UpdatedAt = consents.UpdatedAt
        };

        return (response, null, 200);
    }
}
