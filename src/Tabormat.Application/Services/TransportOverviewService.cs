using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="ITransportOverviewService"/>
/// <remarks>
/// It counts the applications the readiness counts (new, to be completed and approved ones: the children who are coming). It reads the choice of the transport only, never the note or the adults who may
/// collect the child (D-146), the birth number or the health data, so the screen, the PDF and the MCP tool built on it cannot leak them. Reading is the organizer's and the admin's, like the participants.
/// </remarks>
public class TransportOverviewService(
    ICampRepository camps,
    IApplicationRepository applications,
    ILogisticsRepository logistics,
    IChildInfoRepository children,
    IPrimaryGuardianRepository guardians,
    IPdfGeneratorService pdf,
    TeamAccess? team = null) : ITransportOverviewService
{
    public async Task<(TransportOverviewResponse? Response, string? Error, int StatusCode)> GetAsync(
        Guid campId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var camp = await camps.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        var access = ResourceAccess.ForCampWork(camp, new Caller(userId, isAdmin, team), AccessIntent.Read);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var live = (await applications.GetSubmittedLiveByCampIdsAsync([campId], cancellationToken)).Where(ApplicationReadinessCalculator.Applies).ToList();
        var options = await logistics.GetOptionsByCampIdAsync(campId, cancellationToken);
        var response = new TransportOverviewResponse
        {
            CampId = camp.Id,
            CampName = camp.Name,
            StartDate = camp.StartDate,
            EndDate = camp.EndDate,
            ApplicationCount = live.Count,
        };
        if (options.Count == 0)
        {
            return (response, null, 200);
        }

        var ids = live.Select(a => a.Id).ToList();
        var rows = await logistics.GetByApplicationIdsAsync(ids, cancellationToken);
        var childByApplication = await ParticipantLookups.LoadChildInfosAsync(children, ids, cancellationToken);
        var guardianByApplication = await ParticipantLookups.LoadPrimaryGuardiansAsync(guardians, ids, cancellationToken);
        var optionsById = ParticipantTransport.ById(options);

        TransportOverviewChild ChildOf(CampApplication application)
        {
            childByApplication.TryGetValue(application.Id, out var child);
            guardianByApplication.TryGetValue(application.Id, out var guardian);
            return new TransportOverviewChild
            {
                ApplicationId = application.Id,
                FirstName = child?.FirstName,
                LastName = child?.LastName,
                Age = child is null ? null : ParticipantLookups.CalculateAge(child.DateOfBirth, camp.StartDate),
                ParentPhone = ApplicationContact.PhoneOf(guardian),
            };
        }

        foreach (var direction in new[] { TransportDirection.Outbound, TransportDirection.Return })
        {
            var ofDirection = options.Where(o => o.Direction == direction).ToList();
            if (ofDirection.Count == 0)
            {
                continue;
            }

            var choices = live
                .Select(a =>
                {
                    rows.TryGetValue(a.Id, out var row);
                    return (Application: a, Choice: ParticipantTransport.Of(row, direction, optionsById));
                })
                .ToList();

            foreach (var option in ofDirection)
            {
                response.Groups.Add(new TransportOverviewGroup
                {
                    Direction = direction,
                    Kind = TransportOverviewGroupKind.Option,
                    OptionId = option.Id,
                    Name = option.Name,
                    Place = option.Place,
                    Time = option.Time,
                    Children = Ordered(choices.Where(c => c.Choice.Key == option.Id.ToString()).Select(c => ChildOf(c.Application))),
                });
            }

            var own = Ordered(choices.Where(c => c.Choice.Key == TransportLabels.OwnKey).Select(c => ChildOf(c.Application)));
            if (own.Count > 0)
            {
                response.Groups.Add(new TransportOverviewGroup { Direction = direction, Kind = TransportOverviewGroupKind.Own, Name = TransportLabels.Own, Children = own });
            }

            var notChosen = Ordered(choices.Where(c => !c.Choice.IsChosen).Select(c => ChildOf(c.Application)));
            if (notChosen.Count > 0)
            {
                response.Groups.Add(new TransportOverviewGroup { Direction = direction, Kind = TransportOverviewGroupKind.NotChosen, Name = TransportLabels.NotChosen, Children = notChosen });
            }
        }

        return (response, null, 200);
    }

    public async Task<(byte[]? Pdf, string? Error, int StatusCode)> GetPdfAsync(Guid campId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var (overview, error, statusCode) = await GetAsync(campId, userId, isAdmin, cancellationToken);
        if (overview is null)
        {
            return (null, error, statusCode);
        }

        return (pdf.GenerateTransportOverviewPdf(overview), null, 200);
    }

    private static List<TransportOverviewChild> Ordered(IEnumerable<TransportOverviewChild> children) =>
        [.. children
            .OrderBy(c => c.LastName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(c => c.FirstName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(c => c.ApplicationId)];
}
