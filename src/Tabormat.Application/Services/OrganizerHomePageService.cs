using Microsoft.Extensions.Logging;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IOrganizerHomePageService"/>
public class OrganizerHomePageService(IOrganizerRepository organizers, TimeProvider timeProvider, ILogger<OrganizerHomePageService> logger) : IOrganizerHomePageService
{
    public const string OrganizerNotFound = "Pořadatel nenalezen.";
    public const string TooLongError = "Text je příliš dlouhý, nejvýš 2 000 znaků.";

    public async Task<(HomePageSettingsResponse? Response, string? Error, int StatusCode)> GetAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var (organizer, error, statusCode) = await OpenAsync(organizerId, userId, isAdmin, AccessIntent.Read, cancellationToken);
        return organizer is null ? (null, error, statusCode) : (ToResponse(organizer), null, 200);
    }

    public async Task<(HomePageSettingsResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid organizerId, Guid userId, bool isAdmin, HomePageSettingsRequest request, CancellationToken cancellationToken = default)
    {
        var (organizer, error, statusCode) = await OpenAsync(organizerId, userId, isAdmin, AccessIntent.Write, cancellationToken);
        if (organizer is null)
        {
            return (null, error, statusCode);
        }

        var text = string.IsNullOrWhiteSpace(request.NoEventText) ? null : request.NoEventText.Trim();
        if (text is { Length: > SingleEventHome.NoEventTextMaxLength })
        {
            return (null, TooLongError, 400);
        }

        organizer.SingleEventMode = request.SingleEventMode;
        organizer.NoEventText = text;
        organizer.UpdatedAt = timeProvider.GetUtcNow().UtcDateTime;
        await organizers.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Home page of organizer {OrganizerId} saved (single event mode {Mode}, own text {OwnText})",
            organizerId, organizer.SingleEventMode, text is not null);

        return (ToResponse(organizer), null, 200);
    }

    private async Task<(Organizer? Organizer, string? Error, int StatusCode)> OpenAsync(
        Guid organizerId, Guid userId, bool isAdmin, AccessIntent intent, CancellationToken cancellationToken)
    {
        var organizer = await organizers.GetByIdAsync(organizerId, cancellationToken);
        if (organizer is null)
        {
            return (null, OrganizerNotFound, 404);
        }

        var access = ResourceAccess.ForOrganizer(organizer, new Caller(userId, isAdmin), intent);
        return access.IsDenied ? (null, access.Error, access.StatusCode) : (organizer, null, 200);
    }

    private static HomePageSettingsResponse ToResponse(Organizer organizer) => new()
    {
        SingleEventMode = organizer.SingleEventMode,
        NoEventText = organizer.NoEventText
    };
}
