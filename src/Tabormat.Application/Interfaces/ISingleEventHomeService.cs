using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The home page of an instance in the single event mode (<c>Organizer.SingleEventMode</c>): what the public home page and the catalog of a parent show instead of
/// the catalog. A presentation only; the public list, the REST API and the AI tools keep giving the open events.
/// </summary>
public interface ISingleEventHomeService
{
    /// <summary>
    /// The home page in the single event mode, or null when the mode does not apply: it is off, or the instance has no one organization (none yet, or several as
    /// in development and the e2e tests; the organization is the one of <see cref="IBrandingService.GetBrandOrganizerAsync"/>).
    /// The one event is the one that starts first among the "published" events of the organization (registration open, an opening scheduled, or a sent application)
    /// that are not over (the last day, a Prague calendar day, is today or later); null in <see cref="SingleEventHomeResponse.Camp"/> when there is none.
    /// </summary>
    Task<SingleEventHomeResponse?> GetAsync(CancellationToken cancellationToken = default);
}
