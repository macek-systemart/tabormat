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

    // Once per app start, before anyone signs in (the endpoint is anonymous): the public and sign-in pages name the catalog too.
    [EffectMethod(typeof(StoreInitializedAction))]
    public async Task HandleStoreInitializedAction(IDispatcher dispatcher)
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
