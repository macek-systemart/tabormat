using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Shared.DTOs;
using Fluxor;

namespace Tabormat.Frontend.Store.CampDetail;

public class CampDetailEffects
{
    private readonly ITabormatApiClient _apiClient;
    private readonly INotificationService _notificationService;
    private readonly IApiErrorHandler _apiErrorHandler;
    private readonly IState<AuthState> _authState;

    public CampDetailEffects(
        ITabormatApiClient apiClient,
        INotificationService notificationService,
        IApiErrorHandler apiErrorHandler,
        IState<AuthState> authState)
    {
        _apiClient = apiClient;
        _notificationService = notificationService;
        _apiErrorHandler = apiErrorHandler;
        _authState = authState;
    }

    [EffectMethod]
    public async Task HandleLoadCampDetailAction(LoadCampDetailAction action, IDispatcher dispatcher)
    {
        try
        {
            var camp = await _apiClient.GetCampDetailAsync(action.CampId);
            dispatcher.Dispatch(new LoadCampDetailSuccessAction(camp));
        }
        catch (Exception ex)
        {
            var message = _apiErrorHandler.GetErrorMessage(ex);
            dispatcher.Dispatch(new LoadCampDetailFailureAction(message));
            return;
        }

        await LoadReadinessAsync(action.CampId, dispatcher);
    }

    // What still blocks opening the registration (B-027), next to the toggle.
    private async Task LoadReadinessAsync(Guid campId, IDispatcher dispatcher)
    {
        if (_authState.Value.TeamRole is not null)
            return;

        try
        {
            var readiness = await _apiClient.GetRegistrationReadinessAsync(campId);
            dispatcher.Dispatch(new LoadCampRegistrationReadinessSuccessAction(campId, readiness));
        }
        catch (Exception)
        {
            // No box next to the toggle: an opening the server refuses still says why (a toast with its message).
        }
    }

    [EffectMethod]
    public async Task HandleRefreshCampDetailAction(RefreshCampDetailAction action, IDispatcher dispatcher)
    {
        try
        {
            var camp = await _apiClient.GetCampDetailAsync(action.CampId);
            dispatcher.Dispatch(new RefreshCampDetailSuccessAction(camp));
        }
        catch (Exception)
        {
            // The organizer keeps seeing the camp as it was loaded (the page is usable); the next visit of Přehled or a
            // reload of the page tries again. A page-level error would replace the content over a background refresh.
            return;
        }

        await LoadReadinessAsync(action.CampId, dispatcher);
    }

    [EffectMethod]
    public async Task HandleToggleCampRegistrationAction(ToggleCampRegistrationAction action, IDispatcher dispatcher)
    {
        try
        {
            var request = new ToggleRegistrationRequest { IsOpen = action.IsOpen };
            var response = await _apiClient.ToggleRegistrationAsync(action.CampId, request);
            // The response carries only the flag, but the server may also have cleared a passed schedule – reload the camp.
            var reloaded = await TryReloadCampAsync(action.CampId);
            dispatcher.Dispatch(new ToggleCampRegistrationSuccessAction(action.CampId, response.IsRegistrationOpen, reloaded));
            _notificationService.ShowSuccess(response.IsRegistrationOpen
                ? "Registrace otevřena"
                : "Registrace uzavřena");
        }
        catch (Exception ex)
        {
            var message = _apiErrorHandler.GetErrorMessage(ex);

            // A refused opening (400) lists every condition that is not met next to the toggle instead of one toast with
            // the first of them (B-027). When none is unmet any more (another request took the last free camp in the
            // meantime) or the failure is another one, the server's message is the toast.
            if (_authState.Value.TeamRole is null && action.IsOpen && ex is ApiException { StatusCode: 400 }
                && await TryLoadUnmetReadinessAsync(action.CampId) is { } readiness)
            {
                dispatcher.Dispatch(new ToggleCampRegistrationFailureAction(message, action.CampId, readiness));
                return;
            }

            dispatcher.Dispatch(new ToggleCampRegistrationFailureAction(message));
            _notificationService.ShowError(message);
            return;
        }

        await LoadReadinessAsync(action.CampId, dispatcher);
    }

    private async Task<RegistrationReadinessResponse?> TryLoadUnmetReadinessAsync(Guid campId)
    {
        try
        {
            var readiness = await _apiClient.GetRegistrationReadinessAsync(campId);
            return readiness.Conditions.Any(c => !c.IsMet) ? readiness : null;
        }
        catch (Exception)
        {
            // Without the list the refusal is the server's toast, as before B-027.
            return null;
        }
    }

    private async Task<CampDetailResponse?> TryReloadCampAsync(Guid campId)
    {
        try
        {
            return await _apiClient.GetCampDetailAsync(campId);
        }
        catch (Exception)
        {
            // The toggle succeeded; only the schedule shown may be stale until the next load.
            return null;
        }
    }
}
