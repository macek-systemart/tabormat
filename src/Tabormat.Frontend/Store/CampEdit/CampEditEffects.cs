using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.CampForm;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Fluxor;
using Microsoft.AspNetCore.Components;

namespace Tabormat.Frontend.Store.CampEdit;

public class CampEditEffects
{
    private readonly ITabormatApiClient _apiClient;
    private readonly INotificationService _notificationService;
    private readonly NavigationManager _navigation;
    private readonly IState<CampFormState> _state;
    private readonly IEventTypesRefresher _eventTypes;

    public CampEditEffects(
        ITabormatApiClient apiClient,
        INotificationService notificationService,
        NavigationManager navigation,
        IState<CampFormState> state,
        IEventTypesRefresher eventTypes)
    {
        _apiClient = apiClient;
        _notificationService = notificationService;
        _navigation = navigation;
        _state = state;
        _eventTypes = eventTypes;
    }

    [EffectMethod]
    public async Task HandleRefreshCampEditPhotoAction(RefreshCampEditPhotoAction action, IDispatcher dispatcher)
    {
        try
        {
            var camp = await _apiClient.GetCampDetailAsync(action.CampId);
            dispatcher.Dispatch(new SetEditCampPhotoUrlAction(camp.PhotoUrl, camp.Media, action.CampId));
        }
        catch (Exception)
        {
            // The photo is uploaded; only its preview URL could not be refreshed – keep the form as it is.
        }
    }

    [EffectMethod]
    public async Task HandleLoadCampEditAction(LoadCampEditAction action, IDispatcher dispatcher)
    {
        var accLabel = EventTypeLabelService.GetName(_state.Value.EventType, CzechCase.Accusative);
        try
        {
            var camp = await _apiClient.GetCampDetailAsync(action.CampId);
            dispatcher.Dispatch(new LoadCampEditSuccessAction(camp));
        }
        catch (Exception ex)
        {
            var message = ApiServerError.Describe(ex, $"Nepodařilo se načíst {accLabel}.").Message;
            dispatcher.Dispatch(new LoadCampEditFailureAction(message));
        }
    }

    [EffectMethod]
    public async Task HandleUpdateCampAction(UpdateCampAction action, IDispatcher dispatcher)
    {
        var state = _state.Value;
        try
        {
            var request = state.ToUpdateRequest();

            await _apiClient.UpdateCampAsync(action.CampId, request);
            // The type of the event may have changed: the menu and the summaries follow it (D-092).
            await _eventTypes.RefreshAsync(dispatcher);

            var label = EventTypeLabelService.GetNameCapitalized(state.EventType, CzechCase.Nominative);
            var suffix = EventTypeLabelService.GetPastParticipleSuffix(state.EventType);
            // Saved wherever the organizer is now; only the edit page still saving this camp moves on to it (D-065).
            var stillOnTheForm = _state.Value.IsSubmitting && _state.Value.CampId == action.CampId
                && CampFormPages.IsEdit(_navigation, action.CampId);
            dispatcher.Dispatch(new UpdateCampSuccessAction(action.CampId));
            _notificationService.ShowSuccess($"{label} aktualizován{suffix}");
            if (stillOnTheForm)
                _navigation.NavigateTo($"/organizer/camps/{action.CampId}");
        }
        catch (ApiException<ProblemDetails> ex)
        {
            var accLabel = EventTypeLabelService.GetName(state.EventType, CzechCase.Accusative);
            if (CampFormServerErrors.From(ex.Result) is { } fieldErrors)
            {
                // Show the failing field on its step; the reducer drops it when the form is no longer this one (D-065).
                dispatcher.Dispatch(new UpdateCampFailureAction(action.CampId, CampFormServerErrors.CheckFieldsMessage, fieldErrors.Errors, fieldErrors.Step));
                return;
            }

            var message = ApiServerError.MessageOr(ex, $"Nepodařilo se aktualizovat {accLabel}.");
            dispatcher.Dispatch(new UpdateCampFailureAction(action.CampId, message));
        }
        catch (ApiException)
        {
            var accLabel = EventTypeLabelService.GetName(state.EventType, CzechCase.Accusative);
            dispatcher.Dispatch(new UpdateCampFailureAction(action.CampId, $"Nepodařilo se aktualizovat {accLabel}."));
        }
        catch (HttpRequestException)
        {
            dispatcher.Dispatch(new UpdateCampFailureAction(action.CampId, ApiServerError.ConnectionFailed));
        }
        catch (Exception)
        {
            dispatcher.Dispatch(new UpdateCampFailureAction(action.CampId, ApiServerError.Unexpected));
        }
    }

    [EffectMethod]
    public async Task HandleDeleteCampAction(DeleteCampAction action, IDispatcher dispatcher)
    {
        var state = _state.Value;
        var label = EventTypeLabelService.GetNameCapitalized(state.EventType, CzechCase.Nominative);
        var accLabel = EventTypeLabelService.GetName(state.EventType, CzechCase.Accusative);
        var suffix = EventTypeLabelService.GetPastParticipleSuffix(state.EventType);
        try
        {
            await _apiClient.DeleteCampAsync(action.CampId);
            // The last event of a type may be gone: the menu and the summaries follow it (D-092).
            await _eventTypes.RefreshAsync(dispatcher);

            // Deleted wherever the organizer is now; only the edit page still deleting this camp moves on (D-065).
            var stillOnTheForm = _state.Value.IsDeleting && _state.Value.CampId == action.CampId
                && CampFormPages.IsEdit(_navigation, action.CampId);
            dispatcher.Dispatch(new DeleteCampSuccessAction(action.CampId));
            _notificationService.ShowSuccess($"{label} smazán{suffix}");
            if (stillOnTheForm)
                _navigation.NavigateTo("/organizer/camps");
        }
        catch (ApiException<ProblemDetails> ex)
        {
            var message = ApiServerError.MessageOr(ex, $"Nepodařilo se smazat {accLabel}.");
            dispatcher.Dispatch(new DeleteCampFailureAction(action.CampId, message));
        }
        catch (ApiException ex) when (ex.StatusCode == 409)
        {
            dispatcher.Dispatch(new DeleteCampFailureAction(action.CampId, $"{label} nelze smazat, protože má přihlášky."));
        }
        catch (ApiException)
        {
            dispatcher.Dispatch(new DeleteCampFailureAction(action.CampId, $"Nepodařilo se smazat {accLabel}."));
        }
        catch (HttpRequestException)
        {
            dispatcher.Dispatch(new DeleteCampFailureAction(action.CampId, ApiServerError.ConnectionFailed));
        }
        catch (Exception)
        {
            dispatcher.Dispatch(new DeleteCampFailureAction(action.CampId, ApiServerError.Unexpected));
        }
    }
}
