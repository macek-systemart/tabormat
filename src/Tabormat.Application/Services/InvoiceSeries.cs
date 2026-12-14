using System.Globalization;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared;

namespace Tabormat.Application.Services;

/// <summary>
/// One numbering series of invoices to parents (D-054) for one year: its template, the counter that holds its last
/// number and the event code its numbers carry. The allocator takes numbers from it, the numbering settings read and set
/// its next number; both go through this type, so the counter key is built in one place.
/// <list type="bullet">
/// <item>the organizer's series: every camp without an own series; one counter for all those camps;</item>
/// <item>a camp's own series (<see cref="Camp.InvoiceSeriesEnabled"/>): only that camp;</item>
/// <item>uploaded invoices of the organizer: <see cref="UploadedTemplate"/>, apart from the generated numbers, so an
///   uploaded PDF (with its own number printed in it) leaves no gap in the series the organizer issues.</item>
/// </list>
/// A counter is per year only when the template contains the year (the series starts again from 1 every year); a template
/// without a year continues across years. The key never contains the template, so changing it keeps the counter.
/// </summary>
public sealed class InvoiceSeries
{
    /// <summary>Internal number of an invoice the organizer uploads as a PDF (D-054: per organizer, not global).</summary>
    public const string UploadedTemplate = "INV-{RRRR}-{NNNNN}";

    private InvoiceSeries(string counterKey, InvoiceNumberTemplate template, int year, string? eventCode, string? matchEventCode)
    {
        CounterKey = counterKey;
        Template = template;
        Year = year;
        EventCode = eventCode;
        MatchEventCode = matchEventCode;
    }

    /// <summary>Key of the counter row (InvoiceNumberCounters).</summary>
    public string CounterKey { get; }

    public InvoiceNumberTemplate Template { get; }

    /// <summary>Year of the issue date: renders {RRRR}/{RR} and selects the counter of a template with a year.</summary>
    public int Year { get; }

    /// <summary>Event code rendered by {AKCE}.</summary>
    public string? EventCode { get; }

    /// <summary>
    /// Event code the stored numbers of the series carry, or null when {AKCE} of a stored number may be any code (the
    /// organizer's series is shared by camps with different codes).
    /// </summary>
    private string? MatchEventCode { get; }

    /// <summary>The template needs an event code the camp does not have: no number can be rendered.</summary>
    public bool MissesEventCode => Template.UsesEventCode && string.IsNullOrWhiteSpace(EventCode);

    /// <summary>The organizer's series (camps without an own series).</summary>
    public static InvoiceSeries OfOrganizer(Guid organizerId, InvoiceNumberTemplate template, int year, string? eventCode = null) =>
        new(Key($"series:org:{organizerId:N}", template, year), template, year, eventCode, matchEventCode: null);

    /// <summary>The camp's own series.</summary>
    public static InvoiceSeries OfCamp(Guid campId, InvoiceNumberTemplate template, int year, string? eventCode) =>
        new(Key($"series:camp:{campId:N}", template, year), template, year, eventCode, eventCode);

    /// <summary>The series a generated invoice of the camp takes its number from (camp → organizer must be loaded).</summary>
    public static InvoiceSeries ForGenerated(Camp camp, int year)
    {
        var organizer = camp.Organizer
            ?? throw new InvalidOperationException("Invoice numbering needs the camp with its organizer loaded.");
        return camp.InvoiceSeriesEnabled && !string.IsNullOrWhiteSpace(camp.InvoiceNumberTemplate)
            ? OfCamp(camp.Id, InvoiceNumberTemplate.Parse(camp.InvoiceNumberTemplate), year, camp.InvoiceEventCode)
            : OfOrganizer(camp.OrganizerId, InvoiceNumberTemplate.Parse(organizer.InvoiceNumberTemplate), year, camp.InvoiceEventCode);
    }

    /// <summary>The internal series of uploaded invoices of the organizer.</summary>
    public static InvoiceSeries ForUploaded(Guid organizerId, int year)
    {
        var template = InvoiceNumberTemplate.Parse(UploadedTemplate);
        return new InvoiceSeries(Key($"upload:{organizerId:N}", template, year), template, year, null, null);
    }

    /// <summary>The number with the sequence (the event code is checked by <see cref="MissesEventCode"/>).</summary>
    public string Render(int sequence) => Template.Render(Year, sequence, EventCode);

    /// <summary>The sequence of a stored number of this series, or null when the number belongs elsewhere.</summary>
    public int? SequenceOf(string invoiceNumber) => Template.SequenceOf(invoiceNumber, Year, MatchEventCode);

    /// <summary>Highest sequence of the series among the organizer's stored invoices (0 when none).</summary>
    public async Task<int> HighestStoredAsync(IInvoiceRepository invoices, Guid organizerId, CancellationToken cancellationToken)
    {
        var numbers = await invoices.GetInvoiceNumbersOfOrganizerAsync(organizerId, cancellationToken);
        return numbers.Select(SequenceOf).Max() ?? 0;
    }

    /// <summary>The next number the series would give (without reserving it).</summary>
    public async Task<int> PeekNextAsync(IInvoiceRepository invoices, Guid organizerId, CancellationToken cancellationToken)
    {
        var last = await invoices.GetCounterValueAsync(CounterKey, cancellationToken)
            ?? await HighestStoredAsync(invoices, organizerId, cancellationToken);
        return last + 1;
    }

    private static string Key(string scope, InvoiceNumberTemplate template, int year) =>
        template.HasYear ? string.Create(CultureInfo.InvariantCulture, $"{scope}:{year}") : scope;
}
