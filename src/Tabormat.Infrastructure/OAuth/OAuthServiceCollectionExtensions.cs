using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;

namespace Tabormat.Infrastructure.OAuth;

public static class OAuthServiceCollectionExtensions
{
    /// <summary>The authorization server of the MCP server (D-108): settings with their validator, the guarded download of client metadata, the services.</summary>
    public static IServiceCollection AddOAuthServer(this IServiceCollection services, IConfiguration configuration)
    {
        // Allowed origins of /mcp and the limits: checked at start (a limit of 0 would refuse every request, an origin with a path never matches).
        var section = configuration.GetSection(McpSettings.SectionName);
        services.AddOptions<McpSettings>()
            .Bind(section)
            // The binder appends the items it finds to an array that already has values, so Mcp__AllowedOrigins__0 would sit next to the two defaults and the
            // operator could never narrow the list. A list named in the configuration replaces the defaults as a whole.
            .Configure(options =>
            {
                if (section.GetSection(nameof(McpSettings.AllowedOrigins)).Get<string[]>() is { Length: > 0 } named)
                {
                    options.AllowedOrigins = named;
                }

                // The same for the verified hosts: the operator who names them means exactly those (an empty list named with an empty value stays the defaults,
                // as there is no way to tell it from no list; to verify nobody, name a host that no client uses).
                if (section.GetSection(nameof(McpSettings.VerifiedClientHosts)).Get<string[]>() is { Length: > 0 } hosts)
                {
                    options.VerifiedClientHosts = hosts;
                }

                if (section.GetSection(nameof(McpSettings.TrustedNetworks)).Get<string[]>() is { Length: > 0 } networks)
                {
                    options.TrustedNetworks = networks;
                }

                // The redirect addresses replace their defaults as a whole too, and here an empty value (Mcp__RedirectUriPrefixes=) is the empty list: the operator
                // who trusts only Claude must be able to take the callbacks of ChatGPT away.
                if (NamedList(section.GetSection(nameof(McpSettings.RedirectUris))) is { } redirects)
                {
                    options.RedirectUris = redirects;
                }

                if (NamedList(section.GetSection(nameof(McpSettings.RedirectUriPrefixes))) is { } prefixes)
                {
                    options.RedirectUriPrefixes = prefixes;
                }
            })
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<McpSettings>>(sp => new McpSettingsValidator(StrictConfiguration.EnvironmentOf(sp)));
        services.AddHostedService<McpRedirectStartupWarning>();

        // The allowlist of the redirect addresses (D-108), from the validated settings: one instance for the life of the process.
        services.AddSingleton(sp => new OAuthRedirectUriPolicy(sp.GetRequiredService<IOptions<McpSettings>>().Value));

        services.AddSingleton<OAuthUrls>();

        // Budgets per client network that outlive a request (new clients, open requests, failing tokens) and the networks that get a higher limit.
        services.AddSingleton<McpTrustedNetworks>();
        services.AddSingleton<OAuthNetworkBudget>();

        // The download of a client metadata document: resolves, checks and connects in one step (no DNS rebinding), see MetadataConnectGuard.
        services.AddSingleton<MetadataConnectGuard>();
        services.AddSingleton(sp => ClientMetadataHttpClient.Create(sp.GetRequiredService<MetadataConnectGuard>()));
        services.AddSingleton<IClientMetadataFetcher, ClientMetadataFetcher>();
        services.AddSingleton<ClientMetadataRefreshes>();

        services.AddScoped<OAuthClientRegistry>();
        services.AddScoped<OAuthAuthorizationService>();
        services.AddScoped<IOAuthConsentService, OAuthConsentService>();
        services.AddScoped<OAuthTokenService>();
        services.AddScoped<IMcpGrantService, McpGrantService>();
        services.AddScoped<IMcpDocumentLinkService, McpDocumentLinkService>();
        return services;
    }

    /// <summary>
    /// The list the configuration names under <paramref name="section"/>: its items (<c>…__0</c>, <c>…__1</c>), the empty list for an empty value without items,
    /// and null when the key is not there at all (the defaults stay).
    /// </summary>
    private static string[]? NamedList(IConfigurationSection section)
    {
        if (section.GetChildren().Any())
        {
            return section.Get<string[]>() ?? [];
        }

        return section.Value is "" ? [] : null;
    }
}
