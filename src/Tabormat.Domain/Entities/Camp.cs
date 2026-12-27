using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

public class Camp
{
    public Guid Id { get; set; }

    public Guid OrganizerId { get; set; }

    public string Name { get; set; } = string.Empty;

    public EventType EventType { get; set; } = EventType.Camp;

    public DateTime StartDate { get; set; }

    public DateTime EndDate { get; set; }

    public int Capacity { get; set; }

    public decimal Price { get; set; }

    public string Currency { get; set; } = "CZK";

    public string? Description { get; set; }

    public string? WebsiteUrl { get; set; }

    public string? Location { get; set; }

    public int? MinAge { get; set; }

    public int? MaxAge { get; set; }

    public bool IsRegistrationOpen { get; set; } = false;

    public bool ShowCapacity { get; set; } = false;

    /// <summary>A full event takes applications as waiting ones (<c>ApplicationStatus.Waitlisted</c>, D-128) instead of refusing them.</summary>
    public bool AllowWaitlist { get; set; } = true;

    /// <summary>How many days an offered place stays reserved for the parent (<see cref="Tabormat.Shared.WaitlistRules"/>, D-129).</summary>
    public int WaitlistOfferDays { get; set; } = Tabormat.Shared.WaitlistRules.DefaultOfferDays;

    public DateTime? RegistrationOpenFrom { get; set; }

    public DateTime? RegistrationOpenTo { get; set; }

    /// <summary>True exactly when the birth number is a required field of the application; the older half of <see cref="FieldSettings"/>, kept for the contract.</summary>
    public bool RequireBirthNumber { get; set; } = true;

    /// <summary>
    /// The modes of the built-in fields of the application the organizer set (key of <see cref="ApplicationFieldCatalog"/> → name of <see cref="ApplicationFieldMode"/>, as text), or null when he
    /// set none. Read it through <see cref="ApplicationFieldModes.Resolve"/>, write it through <see cref="ApplicationFieldModes.Apply"/>.
    /// </summary>
    public Dictionary<string, string>? FieldSettings { get; set; }

    /// <summary>Null keeps the original built-ins and TermsEnabled semantics. Replace as a whole.</summary>
    public CampConsentSettings? ConsentSettings { get; set; }

    public int TermsVersion { get; set; } = 1;

    public bool TermsEnabled { get; set; } = false;

    public string? TermsText { get; set; }

    /// <summary>
    /// The parent gets the e-mail <c>document_received</c> when a document of his arrives and waits for the review (D-139). On by default, the organizer switches it off per event
    /// when he prefers to confirm in his own way.
    /// </summary>
    public bool SendDocumentReceivedEmail { get; set; } = true;

    /// <summary>The maximum length of <see cref="ParentInfoHtml"/>, before and after the cleaning (D-123).</summary>
    public const int ParentInfoMaxLength = Tabormat.Shared.CampParentInfo.MaxLength;

    /// <summary>
    /// What parents of the accepted applications read about the event (what to bring, when and where to come, the contact during the event; D-123): HTML cleaned by
    /// <c>EmailHtml.Sanitize</c> when it is saved and again when it is given out, or null for nothing. It is also the variable <c>{{campParentInfo}}</c> of the e-mail templates.
    /// </summary>
    public string? ParentInfoHtml { get; set; }

    /// <summary>
    /// The last day (a Prague calendar day, inclusive) on which a parent changes a sent application himself (D-143): the contacts of the guardians, the questions marked "měnit po odeslání", the
    /// transport and the handover. Null means the default, three days before the start of the event (<c>ParentEditWindow</c>), so a change of the start moves it; the organizer sets a day of his own.
    /// </summary>
    public DateTime? ParentEditDeadline { get; set; }

    /// <summary>Path of the cover in Photos, also read by the catalog and the generated poster without loading the gallery.</summary>
    public string? PhotoPath { get; set; }
    public List<CampPhoto> Photos { get; } = [];
    public string? CustomPosterPath { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public DateTime? DeletedAt { get; set; }

    /// <summary>The camp's invoices take numbers from its own series (<see cref="InvoiceNumberTemplate"/>), not the organizer's (D-054).</summary>
    public bool InvoiceSeriesEnabled { get; set; }

    /// <summary>Template of the camp's own invoice series; kept when the own series is switched off.</summary>
    public string? InvoiceNumberTemplate { get; set; }

    /// <summary>Event code rendered by the token {AKCE} (in the camp's own and in the organizer's template).</summary>
    public string? InvoiceEventCode { get; set; }

    public Organizer Organizer { get; set; } = null!;
}
