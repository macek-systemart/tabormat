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

    /// <summary>
    /// Whether the given consents cover the organizer's privacy policy and consent texts as they stand now: the submission and its checklist (the parity of MCP)
    /// ask the same. Null when they do; otherwise the reason. The approval of a sent application asks only whether the consents were given, so a later
    /// change of a text never blocks the applications that were sent.
    /// </summary>
    public static string? CurrentWordingError(ApplicationConsents consents, OrganizerPrivacyPolicy? policy, OrganizerConsentTexts? texts)
    {
        if (policy is null)
            return OrganizerPolicyMissingError;
        if (consents.OrganizerPrivacyPolicyVersion != policy.Version)
            return OrganizerPolicyChangedError;
        if (!OrganizerConsentTextsService.IsComplete(texts))
            return ConsentTextsMissingError;
        return consents.DataProcessingConsentVersion != texts!.DataProcessingVersion
            || consents.OrganizerPrivacyPolicyConsentTextVersion != texts.PrivacyPolicyConsentVersion
            ? ConsentTextsChangedError
            : null;
    }

    private readonly IApplicationRepository _applicationRepository;
    private readonly IApplicationConsentsRepository _consentsRepository;
    private readonly IOrganizerPrivacyPolicyRepository _privacyPolicyRepository;
    private readonly IOrganizerConsentTextsRepository _consentTextsRepository;
    private readonly TimeProvider _timeProvider;

    public ConsentsService(
        IApplicationRepository applicationRepository,
        IApplicationConsentsRepository consentsRepository,
        IOrganizerPrivacyPolicyRepository privacyPolicyRepository,
        IOrganizerConsentTextsRepository consentTextsRepository,
        TimeProvider timeProvider,
        TeamAccess? team = null)
    {
        _team = team;
        _applicationRepository = applicationRepository;
        _consentsRepository = consentsRepository;
        _privacyPolicyRepository = privacyPolicyRepository;
        _consentTextsRepository = consentTextsRepository;
        _timeProvider = timeProvider;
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

    public async Task<(UpsertConsentsResponse? Response, string? Error, int StatusCode)> UpsertConsentsAsync(
        Guid applicationId,
        Guid parentUserId,
        UpsertConsentsRequest request,
        bool isAdmin = false,
        CancellationToken cancellationToken = default)
    {
        // Load application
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

        // The consented policy version comes from the server, never from the client. The client's value only
        // states which version the parent was shown - consent to anything but the current text is rejected.
        OrganizerPrivacyPolicy? currentPolicy = null;
        if (request.OrganizerPrivacyPolicyConsent)
        {
            currentPolicy = await _privacyPolicyRepository.GetByOrganizerIdAsync(application.Camp.OrganizerId, cancellationToken);
            if (currentPolicy is null)
            {
                return (null, OrganizerPolicyMissingError, 400);
            }

            if (request.OrganizerPrivacyPolicyVersion != currentPolicy.Version)
            {
                return (null, OrganizerPolicyChangedError, 400);
            }
        }

        // The parent confirms the organizer's own wording (Tabormat ships none): only the version shown is accepted and the consent keeps the wording.
        OrganizerConsentTexts? texts = null;
        if (request.DataProcessingConsent || request.OrganizerPrivacyPolicyConsent)
        {
            texts = await _consentTextsRepository.GetByOrganizerIdAsync(application.Camp.OrganizerId, cancellationToken);
            if (!OrganizerConsentTextsService.IsComplete(texts))
            {
                return (null, ConsentTextsMissingError, 400);
            }

            if ((request.DataProcessingConsent && request.DataProcessingVersion != texts!.DataProcessingVersion)
                || (request.OrganizerPrivacyPolicyConsent && request.PrivacyPolicyConsentTextVersion != texts!.PrivacyPolicyConsentVersion))
            {
                return (null, ConsentTextsChangedError, 400);
            }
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

        // Handle DataProcessingConsent timestamp + the version and the wording of the organizer's text. A consent given to an older text is
        // re-recorded against the current one; confirming the same text again keeps the time.
        if (request.DataProcessingConsent && (!consents.DataProcessingConsent || consents.DataProcessingConsentVersion != texts!.DataProcessingVersion))
        {
            consents.DataProcessingConsentAt = now;
            consents.DataProcessingConsentVersion = texts!.DataProcessingVersion;
            consents.DataProcessingConsentText = texts.DataProcessingText;
        }
        else if (!request.DataProcessingConsent && consents.DataProcessingConsent)
        {
            // Changing consent from true to false - clear timestamp
            consents.DataProcessingConsentAt = null;
            consents.DataProcessingConsentVersion = 0;
            consents.DataProcessingConsentText = null;
        }

        // Handle CampTermsConsent timestamp + snapshot of the terms text the parent agreed to.
        // A consent given to an older text is re-recorded against the current one.
        var termsText = application.Camp.TermsText;
        if (request.CampTermsConsent && (!consents.CampTermsConsent || consents.CampTermsSnapshot != termsText))
        {
            consents.CampTermsConsentAt = now;
            consents.CampTermsSnapshot = termsText;
        }
        else if (!request.CampTermsConsent && consents.CampTermsConsent)
        {
            // Changing consent from true to false - clear timestamp
            consents.CampTermsConsentAt = null;
            consents.CampTermsSnapshot = null;
        }

        // Handle OrganizerPrivacyPolicyConsent timestamp + server-side versions of the policy and of the text of the confirmation, and its wording
        if (currentPolicy is not null &&
            (!consents.OrganizerPrivacyPolicyConsent || consents.OrganizerPrivacyPolicyVersion != currentPolicy.Version
             || consents.OrganizerPrivacyPolicyConsentTextVersion != texts!.PrivacyPolicyConsentVersion))
        {
            consents.OrganizerPrivacyPolicyConsentAt = now;
            consents.OrganizerPrivacyPolicyVersion = currentPolicy.Version;
            consents.OrganizerPrivacyPolicyConsentTextVersion = texts!.PrivacyPolicyConsentVersion;
            consents.OrganizerPrivacyPolicyConsentText = texts.PrivacyPolicyConsentText;
        }
        else if (!request.OrganizerPrivacyPolicyConsent && consents.OrganizerPrivacyPolicyConsent)
        {
            consents.OrganizerPrivacyPolicyConsentAt = null;
            consents.OrganizerPrivacyPolicyVersion = 0;
            consents.OrganizerPrivacyPolicyConsentTextVersion = 0;
            consents.OrganizerPrivacyPolicyConsentText = null;
        }

        // Update consent fields
        consents.DataProcessingConsent = request.DataProcessingConsent;
        consents.CampTermsConsent = request.CampTermsConsent;
        consents.OrganizerPrivacyPolicyConsent = request.OrganizerPrivacyPolicyConsent;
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
