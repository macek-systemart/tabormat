using System.Net;
using Fluxor;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Auth;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests;

/// <summary>
/// The service graph exactly as Program.cs builds it (<see cref="FrontendServiceCollectionExtensions.AddTabormatFrontend"/>),
/// with the host services (IJSRuntime, NavigationManager) faked and scope validation on, as WebAssemblyHost has it in
/// Development.
/// </summary>
[TestFixture]
public class ProgramDiRegistrationTests
{
    private const string ApiBaseUrl = "https://api.example.com/";

    private static ServiceProvider BuildApp(string apiBaseUrl = ApiBaseUrl, Action<IServiceCollection>? replace = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IJSRuntime, InMemoryLocalStorageJSRuntime>();
        services.AddScoped<NavigationManager, RecordingNavigationManager>();
        services.AddTabormatFrontend(apiBaseUrl);
        replace?.Invoke(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    private static IEnumerable<TestCaseData> PageServices()
    {
        yield return Service<AuthenticationStateProvider, TabormatAuthStateProvider>();
        yield return Service<TabormatAuthStateProvider, TabormatAuthStateProvider>();
        yield return Service<IRefreshTokenService, RefreshTokenService>();
        yield return Service<ITabormatApiClient, TabormatApiClient>();
        yield return Service<IBrowserStorage, BrowserStorage>();
        yield return Service<IToastService, ToastService>();
        yield return Service<INotificationService, NotificationService>();
        yield return Service<IApiErrorHandler, ApiErrorHandler>();
        yield return Service<IFileUploadService, FileUploadService>();
        yield return Service<IFileDownloadService, FileDownloadService>();
        yield return Service<IInboxReplyClient, InboxReplyClient>();
        yield return Service<IEventTypesRefresher, EventTypesRefresher>();
        yield return Service<ISetupAvailability, SetupAvailability>();
        yield return Service<IInstanceInfo, InstanceInfo>();
        yield return Service<IBrandStyles, BrandStyles>();
        yield return Service<IInstanceFeatures, InstanceFeatures>();
        yield return Service<IThemeService, ThemeService>();
        yield return Service<IConsentRequestStash, ConsentRequestStash>();
        yield return Service<IGoogleSignInStash, GoogleSignInStash>();
        yield return Service<ApiUrlProvider, ApiUrlProvider>();
        yield return Service<HttpClient, HttpClient>();
        yield return Service<IAuthorizationService, IAuthorizationService>();
        yield return Service<IStore, IStore>();
        yield return Service<IDispatcher, IDispatcher>();
    }

    private static TestCaseData Service<TService, TImplementation>() =>
        new TestCaseData(typeof(TService), typeof(TImplementation)).SetArgDisplayNames(typeof(TService).Name);

    [TestCaseSource(nameof(PageServices))]
    public void EveryServiceTheAppInjects_ResolvesToItsImplementation(Type service, Type implementation)
    {
        using var root = BuildApp();
        using var scope = root.CreateScope();

        Assert.That(scope.ServiceProvider.GetRequiredService(service), Is.InstanceOf(implementation));
    }

    // The loader of App.razor and the root cascading value read and hand out the same facts of the instance (one per session).
    [Test]
    public void TheFactsOfTheInstance_AreOnePerSession()
    {
        using var root = BuildApp();
        using var scope = root.CreateScope();

        Assert.That(scope.ServiceProvider.GetRequiredService<IInstanceInfo>(), Is.SameAs(scope.ServiceProvider.GetRequiredService<InstanceInfo>()));
    }

    [Test]
    public void TimeProvider_IsTheSystemClock()
    {
        using var root = BuildApp();

        Assert.That(root.GetRequiredService<TimeProvider>(), Is.SameAs(TimeProvider.System));
    }

    // ===== API base URL =====

    [TestCase("https://localhost:5001/")]
    [TestCase("https://api.tabormat.cz/")]
    [TestCase("http://backend:8080/")]
    public void ApiBaseUrl_IsTheBaseOfEveryApiClient_AndOfResourceUrls(string url)
    {
        using var root = BuildApp(url);
        using var scope = root.CreateScope();
        var factory = scope.ServiceProvider.GetRequiredService<IHttpClientFactory>();

        Assert.Multiple(() =>
        {
            Assert.That(scope.ServiceProvider.GetRequiredService<HttpClient>().BaseAddress, Is.EqualTo(new Uri(url)));
            Assert.That(factory.CreateClient(AuthServiceCollectionExtensions.ApiHttpClientName).BaseAddress, Is.EqualTo(new Uri(url)));
            Assert.That(factory.CreateClient(AuthServiceCollectionExtensions.RefreshHttpClientName).BaseAddress, Is.EqualTo(new Uri(url)));
            Assert.That(scope.ServiceProvider.GetRequiredService<ApiUrlProvider>().ToAbsoluteUrl("/api/camps/1/photo"),
                Is.EqualTo(url.TrimEnd('/') + "/api/camps/1/photo"));
        });
    }

    [Test]
    public async Task ApiClient_SendsThroughTheConfiguredClient_WithTheStoredBearerToken()
    {
        var api = new StubHttpMessageHandler();
        api.Respond(HttpStatusCode.OK, "{\"userId\":\"" + Guid.NewGuid() + "\",\"email\":\"rodic@test.cz\",\"role\":\"Parent\"}");
        await using var root = BuildApp(replace: services => services.AddHttpClient(AuthServiceCollectionExtensions.ApiHttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => api));
        await using var scope = root.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TabormatAuthStateProvider>().UpdateTokensAsync("access-token", "refresh-token");

        var me = await scope.ServiceProvider.GetRequiredService<ITabormatApiClient>().GetCurrentUserAsync();

        Assert.Multiple(() =>
        {
            Assert.That(me.Email, Is.EqualTo("rodic@test.cz"));
            Assert.That(api.Requests.Single().Uri!.GetLeftPart(UriPartial.Authority), Is.EqualTo("https://api.example.com"));
            Assert.That(api.Requests.Single().Authorization, Is.EqualTo("Bearer access-token"));
        });
    }

    // ===== Lifetimes that carry behaviour =====

    // IHttpClientFactory builds the handler chain (AuthorizationMessageHandler → RefreshTokenService) in a DI scope of its
    // own, while WebAssemblyHost renders the components (CascadingAuthenticationState, AuthSessionSync) from its app scope.
    // Per-scope auth services would end the session unheard.
    [Test]
    public async Task AuthServices_AreTheSameInstances_InAppScopeAndHttpClientHandlerScope()
    {
        await using var root = BuildApp();
        await using var appScope = root.CreateAsyncScope();
        await using var handlerScope = root.CreateAsyncScope();

        Assert.Multiple(() =>
        {
            Assert.That(handlerScope.ServiceProvider.GetRequiredService<TabormatAuthStateProvider>(),
                Is.SameAs(appScope.ServiceProvider.GetRequiredService<AuthenticationStateProvider>()));
            Assert.That(handlerScope.ServiceProvider.GetRequiredService<IRefreshTokenService>(),
                Is.SameAs(appScope.ServiceProvider.GetRequiredService<IRefreshTokenService>()));
        });
    }

    [Test]
    public async Task RefreshTokenRejected_DuringApiCall_NotifiesAppScopeAuthenticationStateProvider()
    {
        var api = new StubHttpMessageHandler();
        api.Respond(HttpStatusCode.Unauthorized);
        var refresh = new StubHttpMessageHandler();
        refresh.Respond(HttpStatusCode.Unauthorized);
        await using var root = BuildApp(replace: services =>
        {
            services.AddHttpClient(AuthServiceCollectionExtensions.ApiHttpClientName).ConfigurePrimaryHttpMessageHandler(() => api);
            services.AddHttpClient(AuthServiceCollectionExtensions.RefreshHttpClientName).ConfigurePrimaryHttpMessageHandler(() => refresh);
        });
        await using var appScope = root.CreateAsyncScope();
        var appTokens = appScope.ServiceProvider.GetRequiredService<TabormatAuthStateProvider>();
        await appTokens.UpdateTokensAsync("expired-access-token", "rejected-refresh-token");
        Task<AuthenticationState>? notified = null;
        appScope.ServiceProvider.GetRequiredService<AuthenticationStateProvider>().AuthenticationStateChanged += state => notified = state;

        using var response = await appScope.ServiceProvider.GetRequiredService<HttpClient>().GetAsync("api/auth/me");

        Assert.That(notified, Is.Not.Null, "the app-scope provider must hear that the session ended");
        var state = await notified!;
        var token = await appTokens.GetTokenAsync();
        var refreshToken = await appTokens.GetRefreshTokenAsync();
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(refresh.Requests, Has.Count.EqualTo(1), "the 401 went through the refresh");
            Assert.That(state.User.Identity?.IsAuthenticated, Is.False);
            Assert.That(token, Is.Null);
            Assert.That(refreshToken, Is.Null);
            Assert.That(((InMemoryLocalStorageJSRuntime)root.GetRequiredService<IJSRuntime>()).ConsentRequestsCleared, Is.EqualTo(1),
                "the forced logout takes the open consent request of the tab along, through the real stash (D-119)");
        });
    }

    [Test]
    public void DefaultHttpClient_IsANewInstancePerScope()
    {
        using var root = BuildApp();
        using var scope1 = root.CreateScope();
        using var scope2 = root.CreateScope();

        Assert.That(scope2.ServiceProvider.GetRequiredService<HttpClient>(),
            Is.Not.SameAs(scope1.ServiceProvider.GetRequiredService<HttpClient>()));
    }

    /// <summary>The <c>localStorage.*</c> calls of <see cref="BrowserStorage"/> over one in-memory store (a singleton as in WebAssembly).</summary>
    private sealed class InMemoryLocalStorageJSRuntime : IJSRuntime
    {
        private readonly Dictionary<string, string> _items = new();

        /// <summary>How many times the page was told to drop the open consent request of the tab (<c>TabormatConsent.clear</c>, called when a session ends).</summary>
        public int ConsentRequestsCleared { get; private set; }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            if (identifier == "TabormatConsent.clear")
            {
                ConsentRequestsCleared++;
                return ValueTask.FromResult(default(TValue)!);
            }

            var key = (string)args![0]!;
            switch (identifier)
            {
                case "localStorage.getItem":
                    return ValueTask.FromResult(_items.TryGetValue(key, out var value) ? (TValue)(object)value : default!);
                case "localStorage.setItem":
                    _items[key] = (string)args[1]!;
                    return ValueTask.FromResult(default(TValue)!);
                case "localStorage.removeItem":
                    _items.Remove(key);
                    return ValueTask.FromResult(default(TValue)!);
                default:
                    throw new NotSupportedException(identifier);
            }
        }
    }
}
