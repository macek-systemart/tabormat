using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IApplicationReadinessService"/>
public class ApplicationReadinessService(
    IApplicationRepository applications,
    ICampRepository camps,
    IOrganizerRepository organizers,
    ICampRequiredDocumentRepository requiredDocuments,
    IApplicationDocumentRepository documents,
    ICustomFieldRepository customFields,
    ICustomFieldValueRepository customFieldValues,
    IInvoiceRepository invoices,
    IChildInfoRepository children,
    IPrimaryGuardianRepository guardians,
    ILogisticsRepository logistics,
    TimeProvider time) : IApplicationReadinessService
{
    public async Task<(ApplicationReadinessResponse? Response, string? Error, int StatusCode)> GetApplicationReadinessAsync(
        Guid applicationId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var application = await applications.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, ResourceAccess.ApplicationNotFound, 404);
        }

        var caller = new Caller(userId, isAdmin);
        var access = ResourceAccess.ForApplicationRead(application, caller, ResourceAccess.AccessDenied);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var audience = application.ParentId == userId ? ReadinessAudience.Parent : ReadinessAudience.Organizer;
        var items = (await ComputeAsync([application], new Dictionary<Guid, Camp> { [application.CampId] = application.Camp }, audience, cancellationToken))[application.Id];
        var applicable = ApplicationReadinessCalculator.Applies(application);
        var missing = ApplicationReadinessCalculator.Count(items, ReadinessSeverity.Missing);
        var waiting = ApplicationReadinessCalculator.Count(items, ReadinessSeverity.Waiting);
        return (new ApplicationReadinessResponse
        {
            ApplicationId = application.Id,
            CampId = application.CampId,
            Status = application.Status,
            IsApplicable = applicable,
            IsReady = applicable && missing == 0 && waiting == 0,
            MissingCount = missing,
            WaitingCount = waiting,
            Items = [.. items],
        }, null, 200);
    }

    public async Task<(CampReadinessResponse? Response, string? Error, int StatusCode)> GetCampReadinessAsync(
        Guid campId, Guid userId, bool isAdmin, CampReadinessQuery query, CancellationToken cancellationToken = default)
    {
        var camp = await camps.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        var access = ResourceAccess.ForCamp(camp, new Caller(userId, isAdmin), AccessIntent.Read);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var live = (await applications.GetSubmittedLiveByCampIdsAsync([campId], cancellationToken)).Where(ApplicationReadinessCalculator.Applies).ToList();
        var items = await ComputeAsync(live, new Dictionary<Guid, Camp> { [campId] = camp }, ReadinessAudience.Organizer, cancellationToken);

        var open = live
            .Select(a => (Application: a, Items: items[a.Id].Where(i => i.Severity != ReadinessSeverity.Done).ToList()))
            .Where(x => x.Items.Count > 0)
            .ToList();
        var kindCounts = open
            .SelectMany(x => x.Items.Select(i => i.Kind).Distinct())
            .GroupBy(k => k)
            .OrderBy(g => g.Key)
            .Select(g => new ReadinessKindCountResponse { Kind = g.Key, Count = g.Count() })
            .ToList();

        var kinds = query.Kinds is { Count: > 0 } ? query.Kinds.ToHashSet() : null;
        var filtered = open
            .Where(x => query.Status is null || x.Application.Status == query.Status)
            .Where(x => kinds is null || x.Items.Any(i => kinds.Contains(i.Kind)))
            .ToList();

        var (page, pageSize) = Paging.Normalize(query.Page, query.PageSize);
        var pageIds = filtered.Select(x => x.Application.Id).ToList();
        var childByApplication = await ParticipantLookups.LoadChildInfosAsync(children, pageIds, cancellationToken);
        var guardianByApplication = await ParticipantLookups.LoadPrimaryGuardiansAsync(guardians, pageIds, cancellationToken);

        // The fullest gap first: whoever lacks the most is the one to write to; the same count by the name of the child, so the order does not jump between loads.
        var ordered = filtered
            .OrderByDescending(x => ApplicationReadinessCalculator.Count(x.Items, ReadinessSeverity.Missing))
            .ThenBy(x => childByApplication.TryGetValue(x.Application.Id, out var child) ? child.LastName : string.Empty, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(x => childByApplication.TryGetValue(x.Application.Id, out var child) ? child.FirstName : string.Empty, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(x => x.Application.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x =>
            {
                childByApplication.TryGetValue(x.Application.Id, out var child);
                guardianByApplication.TryGetValue(x.Application.Id, out var guardian);
                return new CampReadinessRowResponse
                {
                    ApplicationId = x.Application.Id,
                    Status = x.Application.Status,
                    ChildFirstName = child?.FirstName,
                    ChildLastName = child?.LastName,
                    GuardianName = guardian is null ? null : $"{guardian.FirstName} {guardian.LastName}".Trim(),
                    MissingCount = ApplicationReadinessCalculator.Count(x.Items, ReadinessSeverity.Missing),
                    WaitingCount = ApplicationReadinessCalculator.Count(x.Items, ReadinessSeverity.Waiting),
                    Items = x.Items,
                };
            })
            .ToList();

        return (new CampReadinessResponse
        {
            CampId = camp.Id,
            CampName = camp.Name,
            StartDate = camp.StartDate,
            ApplicableCount = live.Count,
            ReadyCount = live.Count - open.Count,
            KindCounts = kindCounts,
            StatusCounts = [.. open.GroupBy(x => x.Application.Status).OrderBy(g => g.Key).Select(g => new ReadinessStatusCountResponse { Status = g.Key, Count = g.Count() })],
            ApplicableStatusCounts = [.. live.GroupBy(a => a.Status).OrderBy(g => g.Key).Select(g => new ReadinessStatusCountResponse { Status = g.Key, Count = g.Count() })],
            Rows = new PaginatedResponse<CampReadinessRowResponse> { Items = ordered, Page = page, PageSize = pageSize, TotalCount = filtered.Count },
        }, null, 200);
    }

    public async Task<(ReadinessSoonResponse? Response, string? Error, int StatusCode)> GetSoonAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var organizer = await organizers.GetByIdAsync(organizerId, cancellationToken);
        if (organizer is null)
        {
            return (null, "Pořadatel nenalezen.", 404);
        }

        var access = ResourceAccess.ForOrganizer(organizer, new Caller(userId, isAdmin), AccessIntent.Read);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var from = DateTime.SpecifyKind(Today(), DateTimeKind.Utc);
        var soon = await camps.GetStartingBetweenAsync(organizerId, from, from.AddDays(ReadinessSoon.Days), cancellationToken);
        var response = new ReadinessSoonResponse { Days = ReadinessSoon.Days };
        if (soon.Count == 0)
        {
            return (response, null, 200);
        }

        var live = (await applications.GetSubmittedLiveByCampIdsAsync([.. soon.Select(c => c.Id)], cancellationToken)).Where(ApplicationReadinessCalculator.Applies).ToList();
        var items = await ComputeAsync(live, soon.ToDictionary(c => c.Id), ReadinessAudience.Organizer, cancellationToken);
        var notReadyByCamp = live
            .Where(a => items[a.Id].Any(i => i.Severity != ReadinessSeverity.Done))
            .GroupBy(a => a.CampId)
            .ToDictionary(g => g.Key, g => g.Count());
        response.EventCount = notReadyByCamp.Count;
        response.NotReadyApplications = notReadyByCamp.Values.Sum();
        response.FirstCampId = soon.FirstOrDefault(c => notReadyByCamp.ContainsKey(c.Id))?.Id;
        return (response, null, 200);
    }

    public async Task<IReadOnlyDictionary<Guid, int>> CountMissingAsync(IReadOnlyList<CampApplication> list, CancellationToken cancellationToken = default)
    {
        var applicable = list.Where(a => a.Camp is not null && ApplicationReadinessCalculator.Applies(a)).ToList();
        if (applicable.Count == 0)
        {
            return new Dictionary<Guid, int>();
        }

        var items = await ComputeAsync(applicable, applicable.Select(a => a.Camp).DistinctBy(c => c.Id).ToDictionary(c => c.Id), ReadinessAudience.Parent, cancellationToken);
        return applicable.ToDictionary(a => a.Id, a => ApplicationReadinessCalculator.Count(items[a.Id], ReadinessSeverity.Missing));
    }

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<ReadinessItemResponse>>> GetItemsAsync(
        Camp camp, IReadOnlyList<CampApplication> list, ReadinessAudience audience, CancellationToken cancellationToken = default)
    {
        var items = await ComputeAsync(list, new Dictionary<Guid, Camp> { [camp.Id] = camp }, audience, cancellationToken);
        return items.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<ReadinessItemResponse>)pair.Value);
    }

    /// <summary>The items of every application of the list (an empty list for one the readiness does not apply to), read in a fixed number of queries whatever the number of applications (one more per event for its transport options).</summary>
    private async Task<Dictionary<Guid, List<ReadinessItemResponse>>> ComputeAsync(
        IReadOnlyList<CampApplication> list, IReadOnlyDictionary<Guid, Camp> campsById, ReadinessAudience audience, CancellationToken cancellationToken)
    {
        var result = list.ToDictionary(a => a.Id, _ => new List<ReadinessItemResponse>());
        var applicable = list.Where(ApplicationReadinessCalculator.Applies).Where(a => campsById.ContainsKey(a.CampId)).ToList();
        if (applicable.Count == 0)
        {
            return result;
        }

        var applicationIds = applicable.Select(a => a.Id).ToList();
        var campIds = applicable.Select(a => a.CampId).Distinct().ToList();
        var requiredByCamp = (await requiredDocuments.GetByCampIdsAsync(campIds, cancellationToken)).ToLookup(d => d.CampId);
        var fieldsByCamp = (await customFields.GetRequiredByCampIdsAsync(campIds, cancellationToken)).ToLookup(f => f.CampId);
        var documentsByApplication = (await documents.GetByApplicationIdsAsync(applicationIds, cancellationToken)).ToLookup(d => d.ApplicationId);
        var valuesByApplication = (await customFieldValues.GetByApplicationIdsAsync(applicationIds, cancellationToken)).ToLookup(v => v.ApplicationId);
        var invoicesByApplication = (await invoices.GetByApplicationIdsAsync(applicationIds, cancellationToken)).ToLookup(i => i.ApplicationId);

        // Transport (D-145): only an event that offers options asks for a choice; the rows of the applications are read only where there is something to ask.
        var optionsByCamp = new Dictionary<Guid, List<CampTransportOption>>();
        foreach (var campId in campIds)
        {
            var options = await logistics.GetOptionsByCampIdAsync(campId, cancellationToken);
            if (options.Count > 0)
            {
                optionsByCamp[campId] = options;
            }
        }

        var logisticsByApplication = optionsByCamp.Count == 0
            ? new Dictionary<Guid, ApplicationLogistics>()
            : await logistics.GetByApplicationIdsAsync([.. applicable.Where(a => optionsByCamp.ContainsKey(a.CampId)).Select(a => a.Id)], cancellationToken);

        var today = Today();
        foreach (var application in applicable)
        {
            result[application.Id] = ApplicationReadinessCalculator.Items(
                application,
                campsById[application.CampId],
                [.. requiredByCamp[application.CampId]],
                [.. documentsByApplication[application.Id]],
                [.. fieldsByCamp[application.CampId]],
                [.. valuesByApplication[application.Id]],
                [.. invoicesByApplication[application.Id]],
                today,
                audience,
                optionsByCamp.TryGetValue(application.CampId, out var campOptions)
                    ? new TransportReadiness(campOptions, logisticsByApplication.GetValueOrDefault(application.Id))
                    : null);
        }

        return result;
    }

    private DateTime Today() => PragueTime.ToPragueDate(time.GetUtcNow().UtcDateTime);
}
