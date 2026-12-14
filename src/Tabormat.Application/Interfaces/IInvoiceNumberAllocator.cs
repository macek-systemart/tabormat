using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// Number and variable symbol of an invoice to a parent: the only place where they are created, for uploaded and generated
/// invoices alike (D-067). Numbers come from the series of the organizer, or of the camp with its own series, rendered by
/// the series' template (D-054, <c>InvoiceSeries</c>); counters are atomic database rows (D-017), and a number another
/// invoice of the organizer already has is skipped, never repeated. The VS of a generated invoice is the digits of its
/// number (1 to 10 of them), otherwise YY + eight digits; never the VS of another active invoice of the organizer.
/// </summary>
public interface IInvoiceNumberAllocator
{
    /// <summary>
    /// Reserves the internal number of an invoice the organizer uploaded (its VS is the organizer's own, or none). The
    /// number comes from the organizer's series of uploads (<c>INV-{RRRR}-{NNNNN}</c>), not from the template.
    /// </summary>
    /// <param name="camp">Camp of the invoiced application (its organizer).</param>
    /// <param name="issueDate">Issue date as a Prague calendar date (<c>PragueTime.ToStoredCalendarDate</c>).</param>
    /// <returns>The number, or a Czech error with its status code (409 when no free number was found).</returns>
    Task<(string? InvoiceNumber, string? Error, int StatusCode)> AllocateUploadedAsync(
        Camp camp, DateTime issueDate, CancellationToken cancellationToken = default);

    /// <summary>Reserves the number and the variable symbol of an invoice the platform generates.</summary>
    /// <param name="camp">Camp of the invoiced application with its organizer loaded (series, template, event code).</param>
    /// <param name="issueDate">Issue date as a Prague calendar date; its year selects the series and renders the year.</param>
    /// <returns>
    /// The number and VS, or a Czech error with its status code: 400 when the template needs an event code the camp does
    /// not have, 409 when no free number was found.
    /// </returns>
    Task<(InvoiceNumberAllocation? Allocation, string? Error, int StatusCode)> AllocateGeneratedAsync(
        Camp camp, DateTime issueDate, CancellationToken cancellationToken = default);
}

/// <summary>Number and variable symbol reserved for a generated invoice.</summary>
public sealed record InvoiceNumberAllocation(string InvoiceNumber, string VariableSymbol);
