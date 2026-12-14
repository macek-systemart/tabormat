using Tabormat.Frontend.Store.ApplicationNavigation;
using Tabormat.Frontend.Store.ApplicationWizard;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Store.CampCreate;
using Tabormat.Frontend.Store.CampDetail;
using Tabormat.Frontend.Store.CampEdit;
using Tabormat.Frontend.Store.CampForm;
using Tabormat.Frontend.Store.Catalog;
using Tabormat.Frontend.Store.Inbox;
using Tabormat.Frontend.Store.UI;

namespace Tabormat.Frontend.Store;

/// <summary>
/// Every type Fluxor has to register: the states (<c>[FeatureState]</c>), the classes with reducer methods and the classes with effect methods.
/// Fluxor can find them by scanning the whole assembly (<c>ScanAssemblies</c>), but that walks all 1400 types and every method of each by
/// reflection, which costs hundreds of milliseconds of the WebAssembly interpreter at every start of the application (B-481, D-148).
/// <c>FluxorRegistrationTests</c> keeps the list complete: a new state, reducer or effect class that is missing here fails the build of the tests.
/// </summary>
public static class FluxorRegistration
{
    public static IReadOnlyList<Type> Types { get; } =
    [
        typeof(ApplicationNavigationState), typeof(ApplicationNavigationReducers),
        typeof(ApplicationWizardState), typeof(ApplicationWizardReducers),
        typeof(AuthState), typeof(AuthReducers), typeof(SessionResetReducers), typeof(AuthEffects),
        typeof(CampCreateReducers), typeof(CampCreateEffects),
        typeof(CampDetailState), typeof(CampDetailReducers), typeof(CampDetailEffects),
        typeof(CampEditReducers), typeof(CampEditEffects),
        typeof(CampFormState), typeof(CampFormReducers), typeof(CampFormEffects),
        typeof(CatalogState), typeof(CatalogReducers), typeof(CatalogEffects),
        typeof(InboxState), typeof(InboxReducers), typeof(InboxEffects),
        typeof(UIState), typeof(UIReducers), typeof(UIEffects),
    ];
}
