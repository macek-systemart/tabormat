using Tabormat.Shared.Enums;
using Fluxor;

namespace Tabormat.Frontend.Store.CampForm;

/// <summary>
/// The four-step camp form of <c>Pages/Organizer/CampCreate</c> and <c>CampEdit</c> (component
/// <c>Components/Organizer/CampForm/CampFormSteps</c>). Only one of the two pages is open at a time and each resets the
/// state when it opens; what differs between them (creating vs. loading, saving and deleting) are their own actions
/// in <c>Store/CampCreate</c> and <c>Store/CampEdit</c>.
/// </summary>
[FeatureState]
public record CampFormState
{
    // Wizard navigation
    public int CurrentStep { get; init; }

    // Step 1: Basic Info
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public string? WebsiteUrl { get; init; }
    public EventType EventType { get; init; } = EventType.Camp;
    public bool TermsEnabled { get; init; }
    public string? TermsText { get; init; }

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
    public bool RequireBirthNumber { get; init; } = true;
    public bool ShowCapacity { get; init; }

    /// <summary>A full event takes applications as waiting ones (D-128); on by default, like the server's.</summary>
    public bool AllowWaitlist { get; init; } = true;

    /// <summary>How many days an offered place stays reserved (D-129).</summary>
    public int WaitlistOfferDays { get; init; } = Tabormat.Shared.WaitlistRules.DefaultOfferDays;

    // Step 4: Pricing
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
    public Tabormat.Shared.DTOs.RegistrationReadinessResponse? Readiness { get; init; }

    // UI state
    public bool IsSubmitting { get; init; }
    public string? ErrorMessage { get; init; }
    public Dictionary<string, string> ValidationErrors { get; init; } = new();

    // Edit only: the edited camp, its current photo and the load and delete status.
    public Guid? CampId { get; init; }
    public string? PhotoUrl { get; init; }
    public bool IsLoading { get; init; }

    // The camp did not load: the page shows ErrorState instead of an empty form (ErrorMessage alone also carries
    // save/delete failures, which keep the form with the unsaved edits).
    public bool LoadFailed { get; init; }
    public bool IsDeleting { get; init; }
}
