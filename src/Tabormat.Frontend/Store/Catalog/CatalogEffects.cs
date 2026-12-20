using Fluxor;
using Tabormat.Frontend.ApiClient;

namespace Tabormat.Frontend.Store.Catalog;

public class CatalogEffects
{
    private readonly ITabormatApiClient _apiClient;

    public CatalogEffects(ITabormatApiClient apiClient)
    {
        _apiClient = apiClient;
    }

    // At the app start, before anyone signs in (the endpoint is anonymous): the public and sign-in pages name the catalog too.
    [EffectMethod(typeof(StoreInitializedAction))]
    public Task HandleStoreInitializedAction(IDispatcher dispatcher) => LoadAsync(dispatcher);

    // The single event mode is live: the pages that show it ask again whenever they open (a failed read leaves what the store holds).
    [EffectMethod(typeof(RefreshCatalogAction))]
    public Task HandleRefreshCatalogAction(IDispatcher dispatcher) => LoadAsync(dispatcher);

    private async Task LoadAsync(IDispatcher dispatcher)
    {
        try
        {
            var catalog = await _apiClient.GetCatalogAsync();
            dispatcher.Dispatch(new CatalogLoadedAction(catalog.CatalogEventTypes, catalog.SingleEvent));
        }
        catch (Exception)
        {
            // The name is cosmetic: without an answer the catalog is named „akce“ (D-092), which is right for any events
            // (no toast, no error).
            dispatcher.Dispatch(new CatalogFailedAction());
        }
    }
}
