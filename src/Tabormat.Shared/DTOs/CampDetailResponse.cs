using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class CampDetailResponse
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public EventType EventType { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public int Capacity { get; set; }
    public decimal Price { get; set; }
    public string Currency { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? WebsiteUrl { get; set; }
    public string? PhotoUrl { get; set; }
    public CampMediaResponse Media { get; set; } = new();
    public string? Location { get; set; }
    public int? MinAge { get; set; }
    public int? MaxAge { get; set; }
    public bool IsRegistrationOpen { get; set; }

    /// <summary>
    /// A new application would not get a place (D-046, D-129, D-133): every place is held by a submitted application or by an offer of a place to a waiting one, or the
    /// event keeps a waitlist and the free places are for the applications that already wait (the organizer offers them, so a newcomer does not take one first). With
    /// <see cref="AllowWaitlist"/> a new application still goes on as a waiting one. Public, whatever <see cref="ShowCapacity"/> says about the numbers; <see cref="FreePlaces"/>
    /// stays the number of places that are not held.
    /// </summary>
    public bool IsFull { get; set; }
    public bool ShowCapacity { get; set; }

    /// <summary>A full event takes applications as waiting ones (D-128); public, so the parent knows before sending the application what will happen.</summary>
    public bool AllowWaitlist { get; set; }

    /// <summary>How many days an offered place stays reserved for the parent (D-129); the organizer sets it per event.</summary>
    public int WaitlistOfferDays { get; set; }
    public DateTime? RegistrationOpenFrom { get; set; }
    public DateTime? RegistrationOpenTo { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public Guid OrganizerId { get; set; }

    /// <summary>The organizer's name, as the catalog shows it (B-020).</summary>
    public string OrganizerName { get; set; } = string.Empty;

    /// <summary>
    /// The organizer's public contact (B-020): what the organizer already publishes — the profile's contact e-mail (in the
    /// default privacy policy, public, and the Reply-To of every e-mail to parents; it is the login e-mail unless the
    /// organizer set another one) and its web. Never the phone (only parents with an application get it) or billing details.
    /// </summary>
    public string? OrganizerContactEmail { get; set; }
    public string? OrganizerWebsite { get; set; }

    /// <summary>
    /// Free places as the catalog shows them (capacity minus the places held by submitted applications, at least 0);
    /// only when the organizer shows the capacity (<see cref="ShowCapacity"/>), else null (B-020).
    /// </summary>
    public int? FreePlaces { get; set; }
    /// <summary>Whether the birth number is required; the same as its mode Required in <see cref="FieldSettings"/>.</summary>
    public bool RequireBirthNumber { get; set; }

    /// <summary>Every built-in field of the application with the mode that applies (<see cref="ApplicationFieldCatalog"/>).</summary>
    public Dictionary<string, ApplicationFieldMode> FieldSettings { get; set; } = [];

    /// <summary>
    /// B-081: the camp asks for custom fields ("Doplňující údaje") — public, so the wizard shows all its steps before the
    /// visitor signs in; the fields themselves are read by signed-in users.
    /// </summary>
    public bool HasCustomFields { get; set; }

    /// <summary>B-081: the camp asks for documents (the wizard's "Dokumenty" step); public like <see cref="HasCustomFields"/>.</summary>
    public bool HasRequiredDocuments { get; set; }

    /// <summary>D-145: the camp offers transport (the wizard's "Doprava a předání" step); public like <see cref="HasCustomFields"/>.</summary>
    public bool HasTransportOptions { get; set; }
    public bool TermsEnabled { get; set; }
    public string? TermsText { get; set; }

    // Extended data - only for owner or Admin
    public int? TotalApplications { get; set; }
    public int? PendingApplicationCount { get; set; }

    /// <summary>How many applications wait for a place (D-128); only for the owner or the administrator.</summary>
    public int? WaitlistCount { get; set; }

    /// <summary>
    /// How many of them have no open offer (D-133): the ones a free place can still be offered to, and the number the organizer's tile and the overview count as waiting for a
    /// place (an open offer already holds a place of its own). Only for the owner or the administrator.
    /// </summary>
    public int? WaitlistWithoutOfferCount { get; set; }
    public GenderBreakdownResponse? GenderBreakdown { get; set; }

    public CampConsentSettings ConsentSettings { get; set; } = new();
}
