using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="ISingleEventHomeService"/>
public class SingleEventHomeService(IBrandingService brand, ICampRepository camps, TimeProvider timeProvider) : ISingleEventHomeService
{
    public async Task<SingleEventHomeResponse?> GetAsync(CancellationToken cancellationToken = default)
    {
        if (await brand.GetBrandOrganizerAsync(cancellationToken) is not { SingleEventMode: true } organizer)
        {
            return null;
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        // An event is over after its last calendar day in Prague, not after the last day of UTC; its dates are stored as calendar days (00:00 labelled UTC),
        // so today is compared as such, and a time of day on the end date does not stretch the last day.
        var camp = await camps.GetSingleEventAsync(organizer.Id, PragueTime.ToStoredCalendarDate(now), cancellationToken);

        PublicCampListItemResponse? card = null;
        if (camp is not null)
        {
            var stats = await camps.GetApplicationStatsAsync([camp.Id], cancellationToken);
            card = CampService.ToPublicListItem(camp, stats.GetValueOrDefault(camp.Id) ?? CampApplicationStats.Empty, now);
        }

        return new SingleEventHomeResponse
        {
            Camp = card,
            Text = organizer.NoEventText ?? SingleEventHome.DefaultNoEventText,
            OrganizationName = organizer.OrganizationName,
            WebsiteUrl = WebUrl.Safe(organizer.Website)
        };
    }
}
