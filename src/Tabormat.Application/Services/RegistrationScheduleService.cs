using Tabormat.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace Tabormat.Application.Services;

public class RegistrationScheduleService : IRegistrationScheduleService
{
    private readonly ICampRepository _campRepository;
    private readonly IRegistrationOpeningGuard _registrationOpeningGuard;
    private readonly ILogger<RegistrationScheduleService> _logger;
    private readonly TimeProvider _timeProvider;

    public RegistrationScheduleService(
        ICampRepository campRepository,
        IRegistrationOpeningGuard registrationOpeningGuard,
        ILogger<RegistrationScheduleService> logger,
        TimeProvider timeProvider)
    {
        _campRepository = campRepository;
        _registrationOpeningGuard = registrationOpeningGuard;
        _logger = logger;
        _timeProvider = timeProvider;
    }

    public async Task<int> ProcessRegistrationSchedulesAsync(CancellationToken cancellationToken = default)
    {
        var camps = await _campRepository.GetCampsWithScheduledRegistrationAsync(cancellationToken);
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var updatedCount = 0;

        foreach (var camp in camps)
        {
            var changed = false;

            // Open registration if RegistrationOpenFrom is set and current time >= from and registration is not open
            if (camp.RegistrationOpenFrom.HasValue
                && utcNow >= camp.RegistrationOpenFrom.Value
                && !camp.IsRegistrationOpen
                && (!camp.RegistrationOpenTo.HasValue || utcNow <= camp.RegistrationOpenTo.Value))
            {
                // Stejné podmínky jako ruční otevření (zásady ochrany osobních údajů); nesplněné = registrace zůstane
                // zavřená a plánovač to zkusí znovu při dalším běhu.
                var openingError = await _registrationOpeningGuard.EnsureCanOpenAsync(camp, cancellationToken);
                if (openingError is null)
                {
                    camp.IsRegistrationOpen = true;
                    camp.UpdatedAt = utcNow;
                    changed = true;
                    _logger.LogInformation("Opened registration for camp {CampId} '{CampName}'.", camp.Id, camp.Name);
                }
                else
                {
                    _logger.LogWarning("Scheduled registration opening for camp {CampId} skipped: {Reason}", camp.Id, openingError);
                }
            }

            // Close registration if RegistrationOpenTo is set and current time > to and registration is open
            if (camp.RegistrationOpenTo.HasValue
                && utcNow > camp.RegistrationOpenTo.Value
                && camp.IsRegistrationOpen)
            {
                camp.IsRegistrationOpen = false;
                camp.UpdatedAt = utcNow;
                changed = true;
                _logger.LogInformation("Closed registration for camp {CampId} '{CampName}'.", camp.Id, camp.Name);
            }

            if (changed)
            {
                updatedCount++;
            }
        }

        if (updatedCount > 0)
        {
            await _campRepository.SaveChangesAsync(cancellationToken);
        }

        return updatedCount;
    }
}
