using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IBrandingService"/>
public class BrandingService(IOrganizerRepository organizers, IUserRepository users, IDemoMode demo) : IBrandingService
{
    // A demo holds the trial organizations of its visitors beside the sample one, which is the oldest and stays its brand.
    public async Task<Organizer?> GetBrandOrganizerAsync(CancellationToken cancellationToken = default) => demo.IsEnabled
        ? await organizers.GetInstanceOrganizerAsync(cancellationToken)
        : await organizers.GetOnlyAsync(cancellationToken);

    public async Task<BrandInfo> GetAsync(CancellationToken cancellationToken = default) => BrandOf(await GetBrandOrganizerAsync(cancellationToken));

    public async Task<BrandInfo> GetForAccountAsync(string? email, CancellationToken cancellationToken = default)
    {
        if (demo.IsEnabled
            && DemoTrial.OrganizerEmailOf(email) is { } organizerEmail
            && await users.GetByEmailAsync(organizerEmail, cancellationToken) is { } user
            && await organizers.GetByUserIdAsync(user.Id, cancellationToken) is { } organizer)
        {
            return BrandOf(organizer);
        }

        return await GetAsync(cancellationToken);
    }

    private static BrandInfo BrandOf(Organizer? organizer) => organizer is null
        ? BrandInfo.Neutral
        : new BrandInfo(
            NonBlank(organizer.OrganizationName),
            NonBlank(organizer.ShortName),
            // The logo keeps its address when it is replaced; the version (the last change of the organizer) makes the browser load the new one.
            organizer.LogoPath is null ? null : $"/api/organizers/{organizer.Id}/logo?v={organizer.UpdatedAt.Ticks}",
            organizer.BrandColor);

    private static string? NonBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
