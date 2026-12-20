using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.CampForm;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Fluxor;
using Microsoft.AspNetCore.Components;

namespace Tabormat.Frontend.Store.CampCreate;

public class CampCreateEffects
{
    private readonly ITabormatApiClient _apiClient;
    private readonly INotificationService _notificationService;
    private readonly NavigationManager _navigation;
    private readonly IState<CampFormState> _state;
    private readonly IEventTypesRefresher _eventTypes;

    public CampCreateEffects(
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
    public async Task HandleSubmitCampAction(SubmitCampAction action, IDispatcher dispatcher)
    {
        var state = _state.Value;
        try
        {
            var request = state.ToCreateRequest();

            var response = await _apiClient.CreateCampAsync(request);

            // The camp already exists. Offer individual retries, never another CreateCamp request.
            if (action.Media is { } media && !await media.SaveAsync(_apiClient, response.CampId))
            {
                media.CreatedCampId = response.CampId;
                _notificationService.ShowWarning("Akce je vytvořená, ale některé soubory se nepodařilo uložit.");
            }

            // The menu and the summaries are named after the types of his events (D-092): read before the next page shows them.
            await _eventTypes.RefreshAsync(dispatcher);

            var label = EventTypeLabelService.GetNameCapitalized(state.EventType, CzechCase.Nominative);
            var suffix = EventTypeLabelService.GetPastParticipleSuffix(state.EventType);
            // The camp exists wherever the organizer is now; only the page that is still creating it resets and moves on
            // (D-065: a late answer must not reset another camp form or take him away from where he went).
            var stillOnTheForm = _state.Value is { IsSubmitting: true, CampId: null } && CampFormPages.IsCreate(_navigation);
            dispatcher.Dispatch(new SubmitCampSuccessAction(response.CampId));
            _notificationService.ShowSuccess($"{label} vytvořen{suffix}");
            if (stillOnTheForm)
            {
                dispatcher.Dispatch(new ResetCampFormAction());
                if (action.Media?.CreatedCampId is null)
                    _navigation.NavigateTo($"/organizer/camps/{response.CampId}");
            }
        }
        catch (ApiException<ProblemDetails> ex)
        {
            var accLabel = EventTypeLabelService.GetName(state.EventType, CzechCase.Accusative);
            if (CampFormServerErrors.From(ex.Result) is { } fieldErrors)
            {
                // Show the failing field on its step; the reducer drops it when the form is no longer this one (D-065).
                dispatcher.Dispatch(new SubmitCampFailureAction(CampFormServerErrors.CheckFieldsMessage, fieldErrors.Errors, fieldErrors.Step));
                return;
            }

            var message = ApiServerError.MessageOr(ex, $"Nepodařilo se vytvořit {accLabel}.");
            dispatcher.Dispatch(new SubmitCampFailureAction(message));
        }
        catch (ApiException)
        {
            var accLabel = EventTypeLabelService.GetName(state.EventType, CzechCase.Accusative);
            dispatcher.Dispatch(new SubmitCampFailureAction($"Nepodařilo se vytvořit {accLabel}."));
        }
        catch (HttpRequestException)
        {
            dispatcher.Dispatch(new SubmitCampFailureAction(ApiServerError.ConnectionFailed));
        }
        catch (Exception)
        {
            dispatcher.Dispatch(new SubmitCampFailureAction(ApiServerError.Unexpected));
        }
    }
}
