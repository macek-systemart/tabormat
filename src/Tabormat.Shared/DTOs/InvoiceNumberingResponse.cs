namespace Tabormat.Shared.DTOs;

/// <summary>Numbering of the organizer's invoices to parents (D-054): template and the next number of the series.</summary>
public class InvoiceNumberingResponse
{
    /// <summary>Template (<see cref="Tabormat.Shared.InvoiceNumberTemplate"/>).</summary>
    public string Template { get; set; } = string.Empty;

    /// <summary>Sequence the next invoice of <see cref="Year"/> gets (a number already taken is skipped).</summary>
    public int NextNumber { get; set; }

    /// <summary>Current year in Prague: the year of the next number (a template with a year starts again from 1 each year).</summary>
    public int Year { get; set; }
}
