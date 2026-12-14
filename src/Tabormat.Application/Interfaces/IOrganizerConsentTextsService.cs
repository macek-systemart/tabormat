using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The consent texts of the organizer (<see cref="Tabormat.Domain.Entities.OrganizerConsentTexts"/>): the owner reads and writes them, the admin only reads (D-050).
/// </summary>
public interface IOrganizerConsentTextsService
{
    /// <summary>The saved texts, or empty texts with version 0 while the organizer has saved none.</summary>
    Task<(OrganizerConsentTextsResponse? Response, string? Error, int StatusCode)> GetAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    /// <summary>Saves all three texts (10–4 000 characters each); only a text whose wording changed gets a new version.</summary>
    Task<(OrganizerConsentTextsResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid organizerId, Guid userId, bool isAdmin, UpdateOrganizerConsentTextsRequest request, CancellationToken cancellationToken = default);
}
