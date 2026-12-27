using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class UpdateCampResponse
{
    public Guid CampId { get; set; }
    public string Name { get; set; } = string.Empty;
    public EventType EventType { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public int Capacity { get; set; }
    public decimal Price { get; set; }
    public string Currency { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? WebsiteUrl { get; set; }
    public string? Location { get; set; }
    public int? MinAge { get; set; }
    public int? MaxAge { get; set; }
    public DateTime? RegistrationOpenFrom { get; set; }
    public DateTime? RegistrationOpenTo { get; set; }
    /// <summary>Whether the birth number is required; the same as its mode Required in <see cref="FieldSettings"/>.</summary>
    public bool RequireBirthNumber { get; set; }

    /// <summary>Every built-in field of the application with the mode that applies (<see cref="ApplicationFieldCatalog"/>).</summary>
    public Dictionary<string, ApplicationFieldMode> FieldSettings { get; set; } = [];
    public bool ShowCapacity { get; set; }
    public bool AllowWaitlist { get; set; }
    public int WaitlistOfferDays { get; set; }
    public bool TermsEnabled { get; set; }
    public string? TermsText { get; set; }

    public CampConsentSettings ConsentSettings { get; set; } = new();
}
