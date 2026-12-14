namespace Tabormat.Domain.Entities;

/// <summary>
/// Last issued value of one invoice numbering series (e.g. "series:org:{organizerId}:2026" or "vs:2026", D-054). Values
/// are reserved atomically in the database, so concurrent invoice generation never produces the same number twice.
/// </summary>
public class InvoiceNumberCounter
{
    public string SeriesKey { get; set; } = string.Empty;

    public int LastValue { get; set; }
}
