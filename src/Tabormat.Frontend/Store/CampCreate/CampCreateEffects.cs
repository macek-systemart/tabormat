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
    private readonly IFileUploadService _fileUploadService;
    private readonly NavigationManager _navigation;
    private readonly IState<CampFormState> _state;
    private readonly IEventTypesRefresher _eventTypes;

    public CampCreateEffects(
        ITabormatApiClient apiClient,
        INotificationService notificationService,
        IFileUploadService fileUploadService,
        NavigationManager navigation,
        IState<CampFormState> state,
        IEventTypesRefresher eventTypes)
    {
        _apiClient = apiClient;
        _notificationService = notificationService;
        _fileUploadService = fileUploadService;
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

            // Upload photo if provided (non-blocking – camp is already created). The warning shows on the camp detail, which
            // has no photo field: it says the camp is there without the photo and where to add it.
            if (action.Photo != null)
            {
                var uploadResult = await _fileUploadService.UploadCampPhotoAsync(
                    response.CampId, action.Photo.Data, action.Photo.FileName, action.Photo.ContentType);
                if (!uploadResult.Success)
                {
                    var reason = string.IsNullOrWhiteSpace(uploadResult.ErrorMessage) ? "" : $" {uploadResult.ErrorMessage}";
                    var genLabel = EventTypeLabelService.GetName(state.EventType, CzechCase.Genitive);
                    _notificationService.ShowWarning($"Fotku se nepodařilo nahrát.{reason} Přidáte ji v úpravě {genLabel}.");
                }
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
