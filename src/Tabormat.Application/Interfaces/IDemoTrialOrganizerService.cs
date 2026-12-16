using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The trial organization of a visitor of the public demo: a real organization of his own with an event and a few applications, so that he sees his name, logo
/// and colour in the whole application. Only its accounts see it and the nightly reset deletes it with everything else. Nothing about the visitor is asked for.
/// </summary>
public interface IDemoTrialOrganizerService
{
    /// <summary>
    /// Makes the organization with everything in it and signs its organizer in; all of it or nothing. 404 outside a demo, 409 when the demo holds its
    /// <c>Demo:MaxTrialOrganizers</c> already, 503 when others are being made right now.
    /// </summary>
    Task<(CreateDemoOrganizerResponse? Response, string? Error, int StatusCode)> CreateAsync(CreateDemoOrganizerRequest request, CancellationToken cancellationToken);
}
