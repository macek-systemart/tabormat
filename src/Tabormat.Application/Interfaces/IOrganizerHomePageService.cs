using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The settings of the public home page of an organizer (the single event mode and the text for the time there is no event): read and saved by their own
/// service and endpoints, because the profile is saved whole by its own request and would overwrite them. The owner reads and writes, the admin only reads (D-050).
/// </summary>
public interface IOrganizerHomePageService
{
    Task<(HomePageSettingsResponse? Response, string? Error, int StatusCode)> GetAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves the settings: the text trimmed (an empty one is saved as none, the default one stands), 400 when it is longer than
    /// <c>SingleEventHome.NoEventTextMaxLength</c>.
    /// </summary>
    Task<(HomePageSettingsResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid organizerId, Guid userId, bool isAdmin, HomePageSettingsRequest request, CancellationToken cancellationToken = default);
}
