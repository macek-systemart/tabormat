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

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public User User { get; set; } = null!;

    public OrganizerPrivacyPolicy? PrivacyPolicy { get; set; }

    public OrganizerConsentTexts? ConsentTexts { get; set; }
}
