using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Fluxor;

namespace Tabormat.Frontend.Store.CampForm;

/// <summary>
/// The camp form of <c>Pages/Organizer/CampCreate</c> and <c>CampEdit</c> (component
/// <c>Components/Organizer/CampForm/CampFormSteps</c>, steps <see cref="CampFormStep"/>). Only one of the two pages is open at a time and each resets the
/// state when it opens; what differs between them (creating vs. loading, saving and deleting) are their own actions
/// in <c>Store/CampCreate</c> and <c>Store/CampEdit</c>.
/// </summary>
[FeatureState]
public record CampFormState
{
    // Wizard navigation (CampFormStep)
    public int CurrentStep { get; init; }

    // Step 1: Basic Info
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public string? WebsiteUrl { get; init; }
    public EventType EventType { get; init; } = EventType.Camp;

    // Step 2: Dates & Logistics
    public DateOnly? StartDate { get; init; }
    public DateOnly? EndDate { get; init; }
    public string? Location { get; init; }

    // Step 3: Audience & Capacity
    /// <summary>Pre-filled capacity: the field shows a number, so the state must hold the same one.</summary>
    public const int DefaultCapacity = 20;
    public int? Capacity { get; init; } = DefaultCapacity;
    public int? MinAge { get; init; }
    public int? MaxAge { get; init; }
    public bool ShowCapacity { get; init; }

    /// <summary>A full event takes applications as waiting ones (D-128); on by default, like the server's.</summary>
    public bool AllowWaitlist { get; init; } = true;

    /// <summary>How many days an offered place stays reserved (D-129).</summary>
    public int WaitlistOfferDays { get; init; } = Tabormat.Shared.WaitlistRules.DefaultOfferDays;

    // Step 4: Application
    public ApplicationFieldMode DataProcessingMode { get; init; } = ApplicationFieldMode.Required;
    public ApplicationFieldMode PrivacyPolicyMode { get; init; } = ApplicationFieldMode.Required;
    public ApplicationFieldMode TermsMode { get; init; } = ApplicationFieldMode.Hidden;
    public string? TermsText { get; init; }
    public IReadOnlyList<CampCustomConsent> CustomConsents { get; init; } = [];

    // The server's readiness is for the saved modes (or the defaults for a new camp).
    public OrganizerConsentTextsResponse? ConsentTexts { get; init; }
    public RegistrationReadinessResponse? OpeningReadiness
    {
        get
        {
            if (Readiness is null) return null;
            var processing = DataProcessingMode != ApplicationFieldMode.Hidden;
            var policy = PrivacyPolicyMode != ApplicationFieldMode.Hidden;
            if (ConsentTexts is null && (processing || policy)) return Readiness;
            var missing = (processing && string.IsNullOrWhiteSpace(ConsentTexts?.DataProcessingText))
                || (policy && string.IsNullOrWhiteSpace(ConsentTexts?.PrivacyPolicyConsentText));
            var conditions = Readiness.Conditions.Select(condition => condition.Condition != RegistrationCondition.ConsentTexts
                ? condition
                : new RegistrationConditionResponse
                {
                    Condition = RegistrationCondition.ConsentTexts, IsMet = !missing,
                    Message = missing ? "Vyplňte texty souhlasů zapnutých v přihlášce." : "Texty zapnutých souhlasů jsou vyplněné."
                }).ToList();
            return new() { Conditions = conditions, IsRegistrationOpen = Readiness.IsRegistrationOpen, CanOpen = conditions.All(c => c.IsMet) };
        }
    }

    /// <summary>The modes of a new camp: the defaults of the catalog. One instance, so an untouched form equals another one.</summary>
    public static readonly IReadOnlyDictionary<string, ApplicationFieldMode> DefaultFieldModes =
        ApplicationFieldCatalog.All.Where(f => !f.IsLocked).ToDictionary(f => f.Key, f => f.DefaultMode);

    /// <summary>
    /// The mode the organizer set to every built-in field that can be set, also to the fields of a section that is hidden
    /// now: showing the section again brings them back. What applies is <see cref="Fields"/>.
    /// </summary>
    public IReadOnlyDictionary<string, ApplicationFieldMode> FieldModes { get; init; } = DefaultFieldModes;

    /// <summary>The modes as the application will have them: the fields of a hidden section are hidden.</summary>
    public ApplicationFieldModes Fields => ApplicationFieldModes.FromResponse(FieldModes);

    /// <summary>
    /// The organizer's own questions of a new camp in their order, created together with it. An edited camp has none here:
    /// its questions are saved at once (<c>CustomFieldPanel</c>).
    /// </summary>
    public IReadOnlyList<CreateCustomFieldRequest> CustomFields { get; init; } = [];

    // Step 5: Pricing
    public decimal? Price { get; init; }
    public string Currency { get; init; } = "CZK";

    // Step 2: the registration schedule (B-014), UTC instants picked as Prague time.
    public DateTime? RegistrationOpenFrom { get; init; }
    public DateTime? RegistrationOpenTo { get; init; }

    // The schedule as stored when the edited camp loaded (null for a new camp): a time kept as stored may have passed
    // already (RegistrationScheduleRules), a new or changed one must be in the future.
    public DateTime? LoadedRegistrationOpenFrom { get; init; }
    public DateTime? LoadedRegistrationOpenTo { get; init; }

    // The conditions of opening the registration (B-027) for the last step's "Než otevřete registraci"; null until loaded.
    public RegistrationReadinessResponse? Readiness { get; init; }

    // UI state
    public bool IsSubmitting { get; init; }
    public string? ErrorMessage { get; init; }
    public Dictionary<string, string> ValidationErrors { get; init; } = new();

    // Edit only: the edited camp, its current photo and the load and delete status.
    public Guid? CampId { get; init; }
    public string? PhotoUrl { get; init; }
    public CampMediaResponse? Media { get; init; }
    public bool IsLoading { get; init; }

    // The camp did not load: the page shows ErrorState instead of an empty form (ErrorMessage alone also carries
    // save/delete failures, which keep the form with the unsaved edits).
    public bool LoadFailed { get; init; }
    public bool IsDeleting { get; init; }

    /// <summary>What the server holds of the edited camp (<see cref="Input"/> at the load and the last save); null for a new one.</summary>
    public CampFormState? Saved { get; init; }

    /// <summary>
    /// Leaving the page would lose something the organizer entered. The type of a new camp does not count: the page picks
    /// it for an organizer whose events are all of one type.
    /// </summary>
    public bool HasUnsavedChanges
    {
        get
        {
            var saved = Saved ?? new CampFormState { EventType = EventType }.Input();
            return CustomFields.Count > 0
                || FieldModes.Any(mode => saved.FieldModes[mode.Key] != mode.Value)
                || !CustomConsents.SequenceEqual(saved.CustomConsents)
                || Input() with { FieldModes = saved.FieldModes, CustomFields = saved.CustomFields, CustomConsents = saved.CustomConsents } != saved;
        }
    }

    /// <summary>Only what the organizer enters: the same form without the step it is on and what the page is doing with it.</summary>
    public CampFormState Input() => this with
    {
        CurrentStep = 0,
        Readiness = null,
        ConsentTexts = null,
        IsSubmitting = false,
        ErrorMessage = null,
        ValidationErrors = NoErrors,
        CampId = null,
        PhotoUrl = null,
        Media = null,
        IsLoading = false,
        LoadFailed = false,
        IsDeleting = false,
        Saved = null
    };

    private static readonly Dictionary<string, string> NoErrors = new();
}
