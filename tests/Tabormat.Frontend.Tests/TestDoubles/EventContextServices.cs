using Fluxor;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Store.Catalog;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>
/// Registers the stores that name the events in the menu, the lists and the summaries after the types in context (D-092).
/// Without arguments the context is camps only, so a test that asserts the camp wording keeps its fixture short; a test of
/// another wording passes the types explicitly or sets the state of the returned fake.
/// </summary>
public static class EventContextServices
{
    private static readonly EventType[] Camps = [EventType.Camp];

    /// <summary>The user is signed in with events of the given types (camps only by default).</summary>
    public static FakeState<AuthState> AddAuthStateOfEvents(this IServiceCollection services, params EventType[] eventTypes)
    {
        var state = new FakeState<AuthState>(new AuthState { EventTypes = eventTypes.Length == 0 ? Camps : eventTypes });
        services.AddSingleton<IState<AuthState>>(state);
        return state;
    }

    /// <summary>The platform answered and its catalog offers events of the given types (camps only by default).</summary>
    public static FakeState<CatalogState> AddPlatformOfEvents(this IServiceCollection services, params EventType[] catalogEventTypes)
    {
        var state = new FakeState<CatalogState>(new CatalogState
        {
            IsResolved = true,
            CatalogEventTypes = catalogEventTypes.Length == 0 ? Camps : catalogEventTypes
        });
        services.AddSingleton<IState<CatalogState>>(state);
        return state;
    }
}
