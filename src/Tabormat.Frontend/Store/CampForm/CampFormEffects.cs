using Tabormat.Frontend.ApiClient;
using Fluxor;

namespace Tabormat.Frontend.Store.CampForm;

/// <summary>What the camp form loads for both pages: the conditions of opening the registration (B-027).</summary>
public class CampFormEffects
{
    private readonly ITabormatApiClient _apiClient;

    public CampFormEffects(ITabormatApiClient apiClient)
    {
        _apiClient = apiClient;
    }

    [EffectMethod]
    public async Task HandleLoadCampFormReadinessAction(LoadCampFormReadinessAction action, IDispatcher dispatcher)
    {
        try
        {
            var readiness = action.CampId is { } campId
                ? await _apiClient.GetRegistrationReadinessAsync(campId)
                : action.OrganizerId is { } organizerId
                    ? await _apiClient.GetNewCampRegistrationReadinessAsync(organizerId)
                    : null;
            if (readiness is not null)
                dispatcher.Dispatch(new LoadCampFormReadinessSuccessAction(action.CampId, readiness));
        }
        catch (Exception)
        {
            // The last step then shows no "Než otevřete registraci" box; the camp detail lists what is missing when the
            // organizer opens the registration, and the server refuses an opening it does not allow.
        }
    }
}
