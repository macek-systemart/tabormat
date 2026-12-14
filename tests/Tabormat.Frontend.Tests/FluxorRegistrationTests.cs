using System.Reflection;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Tabormat.Frontend.Store;
using Tabormat.Frontend.Store.UI;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests;

/// <summary>
/// Fluxor registers the types listed in <see cref="FluxorRegistration.Types"/> instead of scanning the whole assembly (B-481, D-148). A state,
/// reducer or effect class missing from the list would not break the build, only the screens that use it, so the assembly is scanned here by
/// reflection the way Fluxor would, and what the explicit list registers is compared with what the full scan registers.
/// </summary>
[TestFixture]
public class FluxorRegistrationTests
{
    private const BindingFlags AllMethods = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    /// <summary>What makes a type something Fluxor has to find: a state, a reducer or effect method, or one of its interfaces.</summary>
    private static bool IsFluxorType(Type type) =>
        type.IsDefined(typeof(FeatureStateAttribute), inherit: false)
        || type.GetMethods(AllMethods).Any(m => m.IsDefined(typeof(ReducerMethodAttribute), inherit: false) || m.IsDefined(typeof(EffectMethodAttribute), inherit: false))
        || (!type.IsAbstract && type.GetInterfaces().Any(i => i == typeof(IEffect) || i == typeof(IFeature) || i == typeof(IMiddleware)
                                                              || (i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IReducer<>))));

    private static IEnumerable<Type> FoundInAssembly() => typeof(App).Assembly.GetTypes().Where(IsFluxorType);

    private static ServiceCollection Host()
    {
        var services = new ServiceCollection();
        services.AddScoped<IJSRuntime, SilentJsRuntime>();
        services.AddScoped<NavigationManager, RecordingNavigationManager>();
        return services;
    }

    private static string Describe(ServiceDescriptor d) =>
        $"{d.Lifetime} {d.ServiceType.FullName} -> {d.ImplementationType?.FullName ?? (d.ImplementationFactory is not null ? "factory" : "instance")}";

    private static List<string> FluxorServices(IServiceCollection services) =>
        services
            .Where(d => d.ServiceType.Namespace?.StartsWith("Fluxor", StringComparison.Ordinal) == true
                        || d.ServiceType.FullName?.Contains("Tabormat.Frontend.Store", StringComparison.Ordinal) == true
                        || d.ImplementationType?.FullName?.StartsWith("Tabormat.Frontend.Store", StringComparison.Ordinal) == true)
            .Select(Describe)
            .Order()
            .ToList();

    [Test]
    public void TheListHoldsEveryStateReducerAndEffectClassOfTheAssembly_AndNothingElse()
    {
        var found = FoundInAssembly().Select(t => t.FullName).Order().ToList();
        var listed = FluxorRegistration.Types.Select(t => t.FullName).Order().ToList();

        Assert.Multiple(() =>
        {
            Assert.That(found, Is.Not.Empty);
            Assert.That(listed, Is.Unique, "no type is listed twice");
            Assert.That(listed, Is.EqualTo(found), "FluxorRegistration.Types lists exactly the types with [FeatureState], [ReducerMethod], [EffectMethod] or the Fluxor interfaces");
        });
    }

    [Test]
    public void TheExplicitListRegistersTheSameServicesAsTheScanOfTheWholeAssembly()
    {
        var scanned = Host();
        scanned.AddFluxor(options => options.ScanAssemblies(typeof(App).Assembly));
        var listed = Host();
        listed.AddTabormatFrontend("https://api.example.com/");

        // The application services of AddTabormatFrontend are not Fluxor's; the comparison looks at what Fluxor and the store classes add.
        Assert.That(FluxorServices(listed), Is.EqualTo(FluxorServices(scanned)));
        Assert.That(FluxorServices(listed), Has.Some.Contain("IFeature").And.Some.Contain("Effects"), "the comparison looks at features and effects, not at an empty set");
    }

    [Test]
    public async Task TheStoreOfTheApplication_HasAFeatureForEveryState_AndInitializes()
    {
        var services = Host();
        services.AddTabormatFrontend("https://api.example.com/");
        await using var root = services.BuildServiceProvider();
        await using var scope = root.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IStore>();
        await store.InitializeAsync();

        var states = typeof(App).Assembly.GetTypes().Where(t => t.IsDefined(typeof(FeatureStateAttribute), inherit: false)).Select(t => t.FullName).Order().ToList();

        Assert.Multiple(() =>
        {
            Assert.That(states, Has.Count.GreaterThanOrEqualTo(8));
            Assert.That(store.Features.Keys.Order().ToList(), Is.EqualTo(states), "every [FeatureState] is a feature of the store");
        });
    }

    [Test]
    public async Task AReducerOfTheListedClass_ChangesTheStateOfTheStore()
    {
        var services = Host();
        services.AddTabormatFrontend("https://api.example.com/");
        await using var root = services.BuildServiceProvider();
        await using var scope = root.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IStore>().InitializeAsync();
        var state = scope.ServiceProvider.GetRequiredService<IState<UIState>>();
        var before = state.Value.IsSidebarOpen;

        scope.ServiceProvider.GetRequiredService<IDispatcher>().Dispatch(new SetSidebarOpenAction(!before));

        Assert.That(state.Value.IsSidebarOpen, Is.EqualTo(!before), "the reducers of the explicitly listed classes are wired to their states");
    }

    private sealed class SilentJsRuntime : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => default;

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => default;
    }
}
