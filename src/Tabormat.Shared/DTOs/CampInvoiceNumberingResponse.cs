namespace Tabormat.Shared.DTOs;

/// <summary>
/// Numbering of a camp's invoices (D-054): the camp's own series (when switched on) or the organizer's series, the event
/// code for {AKCE} and the number the next generated invoice gets.
/// </summary>
public class CampInvoiceNumberingResponse
{
    /// <summary>The camp's invoices take numbers from its own series, not from the organizer's.</summary>
    public bool OwnSeriesEnabled { get; set; }

    /// <summary>Template of the camp's own series (kept also while it is switched off).</summary>
    public string? OwnTemplate { get; set; }

    /// <summary>
    /// Sequence of the next invoice of the camp's own series in <see cref="Year"/>; without an own template yet, of a
    /// series with the suggested template <see cref="Tabormat.Shared.InvoiceNumberTemplate.DefaultCamp"/> (usually 1).
    /// </summary>
    public int OwnNextNumber { get; set; }

    /// <summary>Event code rendered by {AKCE}.</summary>
    public string? EventCode { get; set; }

    /// <summary>Template of the organizer's series (used while the own series is off).</summary>
    public string OrganizerTemplate { get; set; } = string.Empty;

    /// <summary>Year of the next number: the requested year, otherwise the current year in Prague.</summary>
    public int Year { get; set; }

    /// <summary>Number the next generated invoice of the camp gets in <see cref="Year"/>, or null when it cannot get one.</summary>
    public string? NextInvoiceNumber { get; set; }

    /// <summary>Why the camp's invoices cannot get a number (the template needs an event code the camp does not have).</summary>
    public string? NextInvoiceNumberError { get; set; }
}
