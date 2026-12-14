namespace Tabormat.Shared.DTOs;

/// <summary>Own invoice series of a camp and its event code (D-054).</summary>
public class UpdateCampInvoiceNumberingRequest
{
    /// <summary>The camp's invoices take numbers from its own series (<see cref="Template"/> is then required).</summary>
    public bool OwnSeriesEnabled { get; set; }

    /// <summary>Template of the camp's own series; kept when the series is switched off.</summary>
    public string? Template { get; set; }

    /// <summary>Sequence of the next invoice of the camp's own series in the current year; null keeps the series where it is.</summary>
    public int? NextNumber { get; set; }

    /// <summary>Event code for {AKCE} (letters without diacritics, digits, '-' and '_', at most 20); empty removes it.</summary>
    public string? EventCode { get; set; }
}
