using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IInvoiceNumberAllocator"/>
public class InvoiceNumberAllocator : IInvoiceNumberAllocator
{
    /// <summary>
    /// Runs of numbers already taken that one allocation skips over before it gives up. A run is skipped in one step (to
    /// the first free number after it), so the limit is only reached when something is badly wrong.
    /// </summary>
    public const int MaxSkips = 20;

    /// <summary>Generated variable symbols of the YY + 8 digits shape tried before giving up (each one is used already).</summary>
    public const int MaxVariableSymbolAttempts = 100;

    public const string NoFreeNumberError =
        "Nepodařilo se najít volné číslo faktury: čísla od nastaveného příštího čísla už mají jiné faktury. " +
        "Nastavte vyšší příští číslo v Číslování faktur a zkuste to znovu.";

    private readonly IInvoiceRepository _invoiceRepository;

    public InvoiceNumberAllocator(IInvoiceRepository invoiceRepository)
    {
        _invoiceRepository = invoiceRepository;
    }

    public async Task<(string? InvoiceNumber, string? Error, int StatusCode)> AllocateUploadedAsync(
        Camp camp, DateTime issueDate, CancellationToken cancellationToken = default)
    {
        var series = InvoiceSeries.ForUploaded(camp.OrganizerId, issueDate.Year);
        var invoiceNumber = await NextFreeNumberAsync(series, camp.OrganizerId, cancellationToken);
        return invoiceNumber is null ? (null, NoFreeNumberError, 409) : (invoiceNumber, null, 200);
    }

    public async Task<(InvoiceNumberAllocation? Allocation, string? Error, int StatusCode)> AllocateGeneratedAsync(
        Camp camp, DateTime issueDate, CancellationToken cancellationToken = default)
    {
        // The year of the series and of the VS follows the issue date printed on the invoice, not "today".
        var series = InvoiceSeries.ForGenerated(camp, issueDate.Year);
        if (series.MissesEventCode)
        {
            // Checked before reserving: a refused invoice does not use up a number.
            return (null, InvoiceNumberTemplate.EventCodeMissingError, 400);
        }

        var invoiceNumber = await NextFreeNumberAsync(series, camp.OrganizerId, cancellationToken);
        if (invoiceNumber is null)
        {
            return (null, NoFreeNumberError, 409);
        }

        var variableSymbol = await VariableSymbolForAsync(invoiceNumber, camp.OrganizerId, issueDate.Year, cancellationToken);
        return (new InvoiceNumberAllocation(invoiceNumber, variableSymbol), null, 200);
    }

    /// <summary>
    /// The next number of the series that no invoice of the organizer has yet. Every value comes from the atomic counter, so
    /// concurrent callers of one series never get the same number. A number already taken (the organizer set the next
    /// number back, or another series rendered the same text) is skipped together with the taken numbers right after it:
    /// D-054 forbids a duplicate, and refusing would stop a bulk generation half way. Null when no free number was found.
    /// </summary>
    private async Task<string?> NextFreeNumberAsync(InvoiceSeries series, Guid organizerId, CancellationToken cancellationToken)
    {
        Task<int> HighestStored(CancellationToken ct) => series.HighestStoredAsync(_invoiceRepository, organizerId, ct);

        var sequence = await _invoiceRepository.ReserveCounterValueAsync(series.CounterKey, HighestStored, 1, cancellationToken);
        for (var skips = 0; ; skips++)
        {
            var invoiceNumber = series.Render(sequence);
            if (!await _invoiceRepository.InvoiceNumberExistsAsync(organizerId, invoiceNumber, cancellationToken))
            {
                return invoiceNumber;
            }

            if (skips == MaxSkips)
            {
                return null;
            }

            // Skip the whole run of taken numbers of the series in one step; the counter still hands out the value, so
            // a concurrent caller that moved past it already gets a higher one.
            var taken = (await _invoiceRepository.GetInvoiceNumbersOfOrganizerAsync(organizerId, cancellationToken))
                .Select(series.SequenceOf)
                .OfType<int>()
                .ToHashSet();
            var free = sequence + 1;
            while (taken.Contains(free))
            {
                free++;
            }

            sequence = await _invoiceRepository.ReserveCounterValueAsync(series.CounterKey, HighestStored, free, cancellationToken);
        }
    }

    /// <summary>
    /// D-054 bod 5: the digits of the number when there are 1 to 10 of them, otherwise YY + 8 digits from the counter of the
    /// year (D-017). Parents pay to the organizer's account, so the VS must not repeat an active invoice of the organizer
    /// (two series can give the same digits, e.g. "LT-20260001" and "20260001", and an uploaded invoice carries any VS);
    /// then the YY + 8 digits symbol is used, skipping symbols already taken.
    /// </summary>
    private async Task<string> VariableSymbolForAsync(string invoiceNumber, Guid organizerId, int year, CancellationToken cancellationToken)
    {
        var fromNumber = InvoiceNumberTemplate.VariableSymbolOf(invoiceNumber);
        if (fromNumber is not null && !await IsTakenAsync(fromNumber))
        {
            return fromNumber;
        }

        for (var attempt = 0; attempt < MaxVariableSymbolAttempts; attempt++)
        {
            var generated = VariableSymbol.ForInvoice(
                year, await _invoiceRepository.ReserveVariableSymbolSequenceAsync(year, cancellationToken));
            if (!await IsTakenAsync(generated))
            {
                return generated;
            }
        }

        throw new InvalidOperationException($"No free variable symbol of the year {year} after {MaxVariableSymbolAttempts} attempts.");

        async Task<bool> IsTakenAsync(string variableSymbol) =>
            await _invoiceRepository.FindActiveInvoiceNumberByVariableSymbolAsync(organizerId, variableSymbol, null, cancellationToken) is not null;
    }
}
