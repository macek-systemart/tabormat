namespace Tabormat.Domain.Entities;

public class Organizer
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public string OrganizationName { get; set; } = string.Empty;

    public string? ShortName { get; set; }

    public string? Website { get; set; }

    public string ContactEmail { get; set; } = string.Empty;

    public string? ContactPhone { get; set; }

    public string? LogoPath { get; set; }

    /// <summary>
    /// The brand color of the organization, <c>#RRGGBB</c> (upper-case); null = none (the default green). The one organization of the instance is its brand:
    /// the colours of the application are derived from it (<c>BrandPalette</c>, <c>GET api/system/branding.css</c>).
    /// </summary>
    public string? BrandColor { get; set; }

    public bool IsVatPayer { get; set; }

    /// <summary>
    /// Template of the numbers of the organizer's invoices to parents (D-054, <c>Tabormat.Shared.InvoiceNumberTemplate</c>).
    /// The next number of the series lives in the counter (InvoiceNumberCounters), not here.
    /// </summary>
    public string InvoiceNumberTemplate { get; set; } = Tabormat.Shared.InvoiceNumberTemplate.Default;

    /// <summary>
    /// The public home page and the catalog of a parent show the one event of the organization instead of the catalog (the single event mode): its card, or
    /// <see cref="NoEventText"/> while there is none. A presentation only; it counts for the one organization of the instance (the one that gives it its brand).
    /// </summary>
    public bool SingleEventMode { get; set; }

    /// <summary>
    /// The plain text the home page shows in the single event mode while there is no event (<c>SingleEventHome.NoEventTextMaxLength</c> characters at most);
    /// null = the default text.
    /// </summary>
    public string? NoEventText { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public User User { get; set; } = null!;

    public OrganizerPrivacyPolicy? PrivacyPolicy { get; set; }

    public OrganizerConsentTexts? ConsentTexts { get; set; }
}
