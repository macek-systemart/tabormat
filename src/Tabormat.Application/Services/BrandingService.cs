using Tabormat.Application.Interfaces;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IBrandingService"/>
public class BrandingService(IOrganizerRepository organizers) : IBrandingService
{
    public async Task<BrandInfo> GetAsync(CancellationToken cancellationToken = default)
    {
        var organizer = await organizers.GetOnlyAsync(cancellationToken);
        if (organizer is null)
        {
            return BrandInfo.Neutral;
        }

        return new BrandInfo(
            NonBlank(organizer.OrganizationName),
            NonBlank(organizer.ShortName),
            // The logo keeps its address when it is replaced; the version (the last change of the organizer) makes the browser load the new one.
            organizer.LogoPath is null ? null : $"/api/organizers/{organizer.Id}/logo?v={organizer.UpdatedAt.Ticks}",
            organizer.BrandColor);
    }

    private static string? NonBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
