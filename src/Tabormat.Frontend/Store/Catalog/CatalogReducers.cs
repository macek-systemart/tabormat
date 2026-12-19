using Fluxor;

namespace Tabormat.Frontend.Store.Catalog;

public static class CatalogReducers
{
    [ReducerMethod]
    public static CatalogState ReduceCatalogLoadedAction(CatalogState state, CatalogLoadedAction action) =>
        state with { CatalogEventTypes = action.CatalogEventTypes, SingleEvent = action.SingleEvent, IsResolved = true };

    [ReducerMethod(typeof(CatalogFailedAction))]
    public static CatalogState ReduceCatalogFailedAction(CatalogState state) =>
        state with { IsResolved = true };
}
