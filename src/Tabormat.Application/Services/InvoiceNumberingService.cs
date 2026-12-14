using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IInvoiceNumberingService"/>
public class InvoiceNumberingService : IInvoiceNumberingService
{
    private const string OrganizerNotFound = "Pořadatel nenalezen.";
    private const string CampNotFound = "Akce nenalezena.";

    private readonly IOrganizerRepository _organizerRepository;
    private readonly ICampRepository _campRepository;
    private readonly IInvoiceRepository _invoiceRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public InvoiceNumberingService(
        IOrganizerRepository organizerRepository,
        ICampRepository campRepository,
        IInvoiceRepository invoiceRepository,
        IUnitOfWork unitOfWork,
        TimeProvider timeProvider)
    {
        _organizerRepository = organizerRepository;
        _campRepository = campRepository;
        _invoiceRepository = invoiceRepository;
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
    }

    public async Task<(InvoiceNumberingResponse? Response, string? Error, int StatusCode)> GetForOrganizerAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var organizer = await _organizerRepository.GetByIdAsync(organizerId, cancellationToken);
        if (organizer is null)
        {
            return (null, OrganizerNotFound, 404);
        }

        var access = ResourceAccess.ForOrganizer(organizer, new Caller(userId, isAdmin), AccessIntent.Read);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        return (await OrganizerResponseAsync(organizer, cancellationToken), null, 200);
    }

    public async Task<(InvoiceNumberingResponse? Response, string? Error, int StatusCode)> UpdateForOrganizerAsync(
        Guid organizerId, Guid userId, bool isAdmin, UpdateInvoiceNumberingRequest request, CancellationToken cancellationToken = default)
    {
        var organizer = await _organizerRepository.GetByIdAsync(organizerId, cancellationToken);
        if (organizer is null)
        {
            return (null, OrganizerNotFound, 404);
        }

        var access = ResourceAccess.ForOrganizer(organizer, new Caller(userId, isAdmin), AccessIntent.Write);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        if (!InvoiceNumberTemplate.TryParse(request.Template, out var template, out var templateError))
        {
            return (null, templateError, 400);
        }

        if (NextNumberError(request.NextNumber) is { } nextNumberError)
        {
            return (null, nextNumberError, 400);
        }

        var year = CurrentYear();
        var current = InvoiceSeries.OfOrganizer(organizerId, InvoiceNumberTemplate.Parse(organizer.InvoiceNumberTemplate), year);
        var updated = InvoiceSeries.OfOrganizer(organizerId, template, year);
        var seriesChanged = !string.Equals(organizer.InvoiceNumberTemplate, template.Text, StringComparison.Ordinal);

        var error = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var conflict = await MoveNextNumberAsync(current, updated, seriesChanged, request.NextNumber, organizerId, ct);
            if (conflict is not null)
            {
                return conflict;
            }

            // The template applies from the next invoice; issued invoices keep their numbers (D-054 bod 4).
            organizer.InvoiceNumberTemplate = template.Text;
            organizer.UpdatedAt = _timeProvider.GetUtcNow().UtcDateTime;
            await _organizerRepository.SaveChangesAsync(ct);
            return null;
        }, cancellationToken);

        return error is not null
            ? (null, error, 409)
            : (await OrganizerResponseAsync(organizer, cancellationToken), null, 200);
    }

    public async Task<(CampInvoiceNumberingResponse? Response, string? Error, int StatusCode)> GetForCampAsync(
        Guid campId, Guid userId, bool isAdmin, int? year, CancellationToken cancellationToken = default)
    {
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, CampNotFound, 404);
        }

        var access = ResourceAccess.ForCamp(camp, new Caller(userId, isAdmin), AccessIntent.Read);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        if (year is < 2000 or > 2099)
        {
            return (null, "Rok musí být mezi 2000 a 2099.", 400);
        }

        return (await CampResponseAsync(camp, year ?? CurrentYear(), cancellationToken), null, 200);
    }

    public async Task<(CampInvoiceNumberingResponse? Response, string? Error, int StatusCode)> UpdateForCampAsync(
        Guid campId, Guid userId, bool isAdmin, UpdateCampInvoiceNumberingRequest request, CancellationToken cancellationToken = default)
    {
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, CampNotFound, 404);
        }

        var access = ResourceAccess.ForCamp(camp, new Caller(userId, isAdmin), AccessIntent.Write);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        if (InvoiceNumberTemplate.ValidateEventCode(request.EventCode) is { } eventCodeError)
        {
            return (null, eventCodeError, 400);
        }

        var eventCode = InvoiceNumberTemplate.NormalizeEventCode(request.EventCode);
        InvoiceNumberTemplate? ownTemplate = null;
        if (!string.IsNullOrWhiteSpace(request.Template))
        {
            if (!InvoiceNumberTemplate.TryParse(request.Template, out var parsed, out var templateError))
            {
                return (null, templateError, 400);
            }

            ownTemplate = parsed;
        }
        else if (request.OwnSeriesEnabled)
        {
            return (null, "Zadejte šablonu vlastní řady faktur akce.", 400);
        }

        if (NextNumberError(request.NextNumber) is { } nextNumberError)
        {
            return (null, nextNumberError, 400);
        }

        // The camp's invoices are numbered by its own template, otherwise by the organizer's; either may use {AKCE}.
        var effectiveTemplate = request.OwnSeriesEnabled ? ownTemplate! : InvoiceNumberTemplate.Parse(camp.Organizer.InvoiceNumberTemplate);
        if (effectiveTemplate.UsesEventCode && eventCode is null)
        {
            return (null, InvoiceNumberTemplate.EventCodeRequiredError, 400);
        }

        var year = CurrentYear();
        var error = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            if (request.OwnSeriesEnabled)
            {
                var currentTemplate = camp.InvoiceNumberTemplate is { Length: > 0 } stored
                    ? InvoiceNumberTemplate.Parse(stored)
                    : ownTemplate!;
                var current = InvoiceSeries.OfCamp(camp.Id, currentTemplate, year, camp.InvoiceEventCode);
                var updated = InvoiceSeries.OfCamp(camp.Id, ownTemplate!, year, eventCode);
                var seriesChanged = !camp.InvoiceSeriesEnabled
                    || !string.Equals(camp.InvoiceNumberTemplate, ownTemplate!.Text, StringComparison.Ordinal)
                    || !string.Equals(camp.InvoiceEventCode, eventCode, StringComparison.Ordinal);
                var conflict = await MoveNextNumberAsync(current, updated, seriesChanged, request.NextNumber, camp.OrganizerId, ct);
                if (conflict is not null)
                {
                    return conflict;
                }
            }

            camp.InvoiceSeriesEnabled = request.OwnSeriesEnabled;
            camp.InvoiceNumberTemplate = ownTemplate?.Text ?? camp.InvoiceNumberTemplate;
            camp.InvoiceEventCode = eventCode;
            camp.UpdatedAt = _timeProvider.GetUtcNow().UtcDateTime;
            await _campRepository.SaveChangesAsync(ct);
            return null;
        }, cancellationToken);

        return error is not null
            ? (null, error, 409)
            : (await CampResponseAsync(camp, year, cancellationToken), null, 200);
    }

    /// <summary>
    /// Sets the counter of the updated series to the next number: the requested one, otherwise the one the current series
    /// would give (a template change keeps the counter going, also when the year token comes or goes and the counter key
    /// with it; D-054 bod 4). The next number of a changed series must not repeat an issued invoice of the organizer
    /// (D-054 bod 3); a Czech error then, nothing written.
    /// </summary>
    private async Task<string?> MoveNextNumberAsync(
        InvoiceSeries current, InvoiceSeries updated, bool seriesChanged, int? requestedNext, Guid organizerId, CancellationToken cancellationToken)
    {
        var next = requestedNext ?? await current.PeekNextAsync(_invoiceRepository, organizerId, cancellationToken);
        var counterMoves = next != await updated.PeekNextAsync(_invoiceRepository, organizerId, cancellationToken);
        if (!counterMoves && !seriesChanged)
        {
            return null;
        }

        var numbers = await _invoiceRepository.GetInvoiceNumbersOfOrganizerAsync(organizerId, cancellationToken);
        var taken = numbers.FirstOrDefault(number => updated.SequenceOf(number) == next);
        if (taken is not null)
        {
            return $"Pořadové číslo {next} už v této řadě má faktura {taken}. Nastavte vyšší příští číslo.";
        }

        if (counterMoves)
        {
            await _invoiceRepository.SetCounterValueAsync(updated.CounterKey, next - 1, cancellationToken);
        }

        return null;
    }

    private async Task<InvoiceNumberingResponse> OrganizerResponseAsync(Organizer organizer, CancellationToken cancellationToken)
    {
        var year = CurrentYear();
        var series = InvoiceSeries.OfOrganizer(organizer.Id, InvoiceNumberTemplate.Parse(organizer.InvoiceNumberTemplate), year);
        return new InvoiceNumberingResponse
        {
            Template = organizer.InvoiceNumberTemplate,
            NextNumber = await NextFreeAsync(series, organizer.Id, cancellationToken),
            Year = year,
        };
    }

    private async Task<CampInvoiceNumberingResponse> CampResponseAsync(Camp camp, int year, CancellationToken cancellationToken)
    {
        // Without an own template yet, the camp's series is shown with the suggested template the form starts from: its
        // next number is then 1, not the organizer's next number (which an own series of another template must not take).
        var ownTemplate = InvoiceNumberTemplate.Parse(
            camp.InvoiceNumberTemplate is { Length: > 0 } stored ? stored : InvoiceNumberTemplate.DefaultCamp);
        var ownSeries = InvoiceSeries.OfCamp(camp.Id, ownTemplate, year, camp.InvoiceEventCode);
        var response = new CampInvoiceNumberingResponse
        {
            OwnSeriesEnabled = camp.InvoiceSeriesEnabled,
            OwnTemplate = camp.InvoiceNumberTemplate,
            OwnNextNumber = await NextFreeAsync(ownSeries, camp.OrganizerId, cancellationToken),
            EventCode = camp.InvoiceEventCode,
            OrganizerTemplate = camp.Organizer.InvoiceNumberTemplate,
            Year = year,
        };

        var effective = InvoiceSeries.ForGenerated(camp, year);
        if (effective.MissesEventCode)
        {
            response.NextInvoiceNumberError = InvoiceNumberTemplate.EventCodeMissingError;
        }
        else
        {
            response.NextInvoiceNumber = effective.Render(await NextFreeAsync(effective, camp.OrganizerId, cancellationToken));
        }

        return response;
    }

    /// <summary>The next number of the series as the allocator would give it now: numbers already taken are skipped.</summary>
    private async Task<int> NextFreeAsync(InvoiceSeries series, Guid organizerId, CancellationToken cancellationToken)
    {
        var next = await series.PeekNextAsync(_invoiceRepository, organizerId, cancellationToken);
        var taken = (await _invoiceRepository.GetInvoiceNumbersOfOrganizerAsync(organizerId, cancellationToken))
            .Select(series.SequenceOf)
            .OfType<int>()
            .ToHashSet();
        while (taken.Contains(next))
        {
            next++;
        }

        return next;
    }

    // InvoiceNumberTemplate.MaxSequence written for people.
    private const string NextNumberOutOfRange = "Příští číslo musí být mezi 1 a 99 999 999.";

    private static string? NextNumberError(int? nextNumber) =>
        nextNumber is < 1 or > InvoiceNumberTemplate.MaxSequence ? NextNumberOutOfRange : null;

    private int CurrentYear() => PragueTime.ToPragueDate(_timeProvider.GetUtcNow().UtcDateTime).Year;
}
