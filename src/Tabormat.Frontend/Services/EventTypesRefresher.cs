using Fluxor;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Store.Auth;

namespace Tabormat.Frontend.Services;

/// <summary>
/// Reads the types of the events of the signed-in user again (D-092). The menu and the summaries are named after them, so
/// they follow the organizer's own change: his first event of another type, the last event of a type deleted. The effects
/// that save or delete an event await it before they report success and navigate, so the next page is named right at once.
/// </summary>
public interface IEventTypesRefresher
{
    /// <summary>Never throws: a failed read leaves the names as they were and the next sign-in or reload corrects them.</summary>
    Task RefreshAsync(IDispatcher dispatcher);
}

public sealed class EventTypesRefresher(ITabormatApiClient apiClient) : IEventTypesRefresher
{
    public async Task RefreshAsync(IDispatcher dispatcher)
    {
        try
        {
            var currentUser = await apiClient.GetCurrentUserAsync();
            if (currentUser?.EventTypes is { } eventTypes)
            {
                dispatcher.Dispatch(new EventTypesRefreshedAction(eventTypes.ToList()));
            }
        }
        catch (Exception)
        {
            // The names only lag behind until the next reload.
        }
    }
}
