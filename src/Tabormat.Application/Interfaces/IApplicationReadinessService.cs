using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The filter and the page of the table "Připravenost" of an event: the applications that have an item of one of <paramref name="Kinds"/> (all kinds when empty) and are in
/// <paramref name="Status"/> (any when null).
/// </summary>
public sealed record CampReadinessQuery(IReadOnlyList<ReadinessItemKind>? Kinds, ApplicationStatus? Status, int Page, int PageSize);

/// <summary>
/// What the submitted applications still lack (D-124, W7): documents, completion, invoice, required answers. One rule (<see cref="ApplicationReadinessCalculator"/>) for the card of the
/// parent, the table and the tile of the organizer, the list in an e-mail and the tools of the assistant, and one batch of queries for a whole event, never one per application.
/// </summary>
public interface IApplicationReadinessService
{
    /// <summary>The readiness of one application: for its parent, the organizer of its event or the admin; a draft is not found for the organizer.</summary>
    Task<(ApplicationReadinessResponse? Response, string? Error, int StatusCode)> GetApplicationReadinessAsync(
        Guid applicationId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    /// <summary>The readiness of the applications of an event: the organizer of the event or the admin.</summary>
    Task<(CampReadinessResponse? Response, string? Error, int StatusCode)> GetCampReadinessAsync(
        Guid campId, Guid userId, bool isAdmin, CampReadinessQuery query, CancellationToken cancellationToken = default);

    /// <summary>The applications of the events of the organizer that start within <see cref="ReadinessSoon.Days"/> days and are not ready (the tile of the dashboard).</summary>
    Task<(ReadinessSoonResponse? Response, string? Error, int StatusCode)> GetSoonAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    /// <summary>
    /// The number of missing items of each application the readiness applies to (an application it does not apply to is not in the answer), for the list of a parent. The events are read from
    /// <see cref="CampApplication.Camp"/>, which the caller has loaded; no authorization is checked, the applications are ones the caller has already read.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, int>> CountMissingAsync(IReadOnlyList<CampApplication> applications, CancellationToken cancellationToken = default);

    /// <summary>
    /// The items of each of the applications of one event (every severity; an application the readiness does not apply to has none), for the list that an e-mail to the parents carries. No
    /// authorization is checked: the caller has checked the event and chosen the applications.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<ReadinessItemResponse>>> GetItemsAsync(
        Camp camp, IReadOnlyList<CampApplication> applications, ReadinessAudience audience, CancellationToken cancellationToken = default);
}

/// <summary>The window of the tile on the dashboard.</summary>
public static class ReadinessSoon
{
    /// <summary>The events that start within this many days (today included) count for the tile.</summary>
    public const int Days = 14;
}
