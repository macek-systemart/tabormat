using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Services;

namespace Tabormat.Frontend.Auth;

public static class AuthServiceCollectionExtensions
{
    /// <summary>Named client of <see cref="RefreshTokenService"/>: no auth handler, so a refresh never recurses.</summary>
    public const string RefreshHttpClientName = "TabormatAuthRefresh";

    /// <summary>Named client behind the injected <see cref="HttpClient"/> and <see cref="ITabormatApiClient"/>.</summary>
    public const string ApiHttpClientName = "TabormatApi";

    /// <summary>
    /// Token storage, authentication state, token refresh and the API HttpClient with <see cref="AuthorizationMessageHandler"/>.
    /// </summary>
    /// <remarks>
    /// Storage, auth state provider and refresh service are singletons: IHttpClientFactory builds the handler chain in
    /// a DI scope of its own, while WebAssemblyHost renders the components from its app scope. Scoped, the handler
    /// would log out a second provider instance that CascadingAuthenticationState and AuthSessionSync never hear.
    /// (WebAssembly has one user per app; IJSRuntime is a singleton there.)
    /// </remarks>
    public static IServiceCollection AddTabormatApiAuth(this IServiceCollection services, string apiBaseUrl)
    {
        // Browser localStorage (AuthStateProvider depends on it)
        services.AddSingleton<IBrowserStorage, BrowserStorage>();

        // Authentication state provider (concrete + interface, one instance)
        services.AddSingleton<TabormatAuthStateProvider>();
        services.AddSingleton<AuthenticationStateProvider>(sp => sp.GetRequiredService<TabormatAuthStateProvider>());
        services.AddAuthorizationCore();

        // AuthorizationMessageHandler (transient – one per HttpClient pipeline)
        services.AddTransient<AuthorizationMessageHandler>();

        // RefreshTokenService – its own client without the auth handler (avoids a circular dependency)
        services.AddHttpClient(RefreshHttpClientName, client => client.BaseAddress = new Uri(apiBaseUrl));
        services.AddSingleton<IRefreshTokenService>(sp => new RefreshTokenService(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(RefreshHttpClientName),
            sp.GetRequiredService<TabormatAuthStateProvider>()));

        // Primary HttpClient with AuthorizationMessageHandler in pipeline
        services.AddHttpClient(ApiHttpClientName, client => client.BaseAddress = new Uri(apiBaseUrl))
            .AddHttpMessageHandler<AuthorizationMessageHandler>();

        // Default HttpClient (for non-API use or direct injection)
        services.AddScoped(sp => sp.GetRequiredService<IHttpClientFactory>().CreateClient(ApiHttpClientName));

        // NSwag API client (typed, uses the configured HttpClient)
        services.AddScoped<ITabormatApiClient, TabormatApiClient>(sp => new TabormatApiClient(sp.GetRequiredService<HttpClient>()));

        return services;
    }
}
