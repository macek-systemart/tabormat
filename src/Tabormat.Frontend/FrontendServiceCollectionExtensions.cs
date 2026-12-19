using Fluxor;
using Fluxor.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.Auth;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store;

namespace Tabormat.Frontend;

public static class FrontendServiceCollectionExtensions
{
    /// <summary>
    /// Every application service of the frontend (Program.cs calls this; the DI tests build the same graph). The host
    /// provides <c>IJSRuntime</c> and <c>NavigationManager</c>.
    /// </summary>
    /// <param name="configureFluxor">Extra Fluxor options of the host, e.g. Redux DevTools.</param>
    public static IServiceCollection AddTabormatFrontend(this IServiceCollection services, string apiBaseUrl,
        Action<FluxorOptions>? configureFluxor = null)
    {
        // Time source (toast auto-dismiss timers)
        services.AddSingleton(TimeProvider.System);

        // Toast state (rendered by ToastHost in App.razor)
        services.AddScoped<IToastService, ToastService>();

        // Token storage, authentication state, token refresh, API HttpClient + NSwag client
        services.AddTabormatApiAuth(apiBaseUrl);

        // Fluxor state management; the types are listed, not scanned from the whole assembly (B-481, D-148: the scan costs at every start)
        services.AddFluxor(options =>
        {
            options.ScanTypes(FluxorRegistration.Types[0], FluxorRegistration.Types.Skip(1).ToArray());
            configureFluxor?.Invoke(options);
        });

        // Notification service (wraps IToastService)
        services.AddScoped<INotificationService, NotificationService>();

        // API error handler (ProblemDetails deserialization, Czech error messages, toast notifications)
        services.AddScoped<IApiErrorHandler, ApiErrorHandler>();

        // File upload service (logo and camp photo uploads with client-side validation)
        services.AddScoped<IFileUploadService, FileUploadService>();

        // Theme service (JS interop for dark mode toggle on <html> element)
        services.AddScoped<IThemeService, ThemeService>();

        // File download service (fetches bytes via HttpClient + triggers browser download via JS interop)
        services.AddScoped<IFileDownloadService, FileDownloadService>();

        // The reply to an e-mail of the mailbox: multipart with attachments, which the generated client cannot send (D-101).
        services.AddScoped<IInboxReplyClient, InboxReplyClient>();

        // The types of the events of the user, read again after the organizer changes his events (D-092).
        services.AddScoped<IEventTypesRefresher, EventTypesRefresher>();

        // The id of the request the consent page of the AI connection decides (held by js/consent-boot.js for this tab only, D-118).
        services.AddSingleton<IConsentRequestStash, ConsentRequestStash>(); // the singleton session provider clears it at logout

        // The binding of a sign-in with Google to the tab that started it (sessionStorage), sent with the ticket of Google's return.
        services.AddScoped<IGoogleSignInStash, GoogleSignInStash>();

        // Whether the consent page has the user's attention (visible, focused for half a second): no decision before that, against DoubleClickjacking (D-119).
        services.AddScoped<IConsentAttention, ConsentAttention>();

        // Whether the first-run setup is open: the link on the login and the home page and the closed view of /setup.
        services.AddScoped<ISetupAvailability, SetupAvailability>();

        // The public facts of the instance (brand, build, link to the support): read once at start (InstanceInfoLoader in App.razor), cascaded to every page.
        services.AddInstanceInfo();

        // The colours of the brand on the page: the preview in the profile and the saved brand shown without a reload.
        services.AddScoped<IBrandStyles, BrandStyles>();

        // What the instance offers (the AI assistant, the public demo): read once before sign-in and kept for the session.
        services.AddScoped<IInstanceFeatures, InstanceFeatures>();

        // API URL provider (prefixes API base URL for resource URLs used in <img> tags)
        services.AddSingleton(new ApiUrlProvider(apiBaseUrl));

        return services;
    }
}
