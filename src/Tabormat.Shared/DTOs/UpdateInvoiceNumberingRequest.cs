namespace Tabormat.Shared.DTOs;

/// <summary>
/// New template and next number of the organizer's invoice series (D-054). The template applies from the next invoice;
/// issued invoices keep their numbers. Without <see cref="NextNumber"/> the series continues where it is.
/// </summary>
public class UpdateInvoiceNumberingRequest
{
    public string Template { get; set; } = string.Empty;

    /// <summary>Sequence of the next invoice of the current year, 1 to 99 999 999; must not repeat an issued invoice.</summary>
    public int? NextNumber { get; set; }
}
