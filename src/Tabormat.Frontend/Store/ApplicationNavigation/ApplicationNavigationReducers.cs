using Fluxor;

namespace Tabormat.Frontend.Store.ApplicationNavigation;

public static class ApplicationNavigationReducers
{
    // A list of documents or invoices may name an application twice: the detail steps over applications, each once, in
    // the order of its first row.
    [ReducerMethod]
    public static ApplicationNavigationState ReduceSetApplicationNavigationAction(
        ApplicationNavigationState state, SetApplicationNavigationAction action) =>
        new()
        {
            Items = action.Items.Distinct().ToList(),
            SourceLabel = action.SourceLabel,
            SourceUrl = action.SourceUrl,
        };
}
