using Microsoft.Extensions.Configuration;
using Tabormat.Infrastructure.Data;

namespace Tabormat.Api.Startup;

/// <summary>
/// What a hosting platform gives in names of its own, used for the settings the instance does not set itself:
/// <list type="bullet">
/// <item><c>DATABASE_URL</c> (Railway, Render: <c>postgresql://user:password@host:port/database</c>) becomes <c>ConnectionStrings:tabormatdb</c>
/// (<see cref="PostgresUrl"/>);</item>
/// <item><c>RENDER_EXTERNAL_URL</c> (Render, <c>https://name.onrender.com</c>) or <c>RAILWAY_PUBLIC_DOMAIN</c> (Railway, a host name) becomes the
/// address of the instance, <c>Frontend:BaseUrl</c> and <c>PublicUrls:Api</c> (one origin, the same value), but only when neither of the two is set:
/// one set by hand and the other from the platform would be two origins.</item>
/// </list>
/// A setting counts as set when a source other than the appsettings files gives it a value that is not blank: those files carry the development
/// defaults (a database on localhost, localhost addresses), which a platform value replaces. What the environment (<c>ConnectionStrings__tabormatdb</c>,
/// <c>Frontend__BaseUrl</c>, <c>PublicUrls__Api</c>), the command line or a test sets always wins. The values are added as the last source.
/// </summary>
public static class HostingDefaults
{
    public const string DatabaseUrlKey = "DATABASE_URL";
    public const string RenderExternalUrlKey = "RENDER_EXTERNAL_URL";
    public const string RailwayPublicDomainKey = "RAILWAY_PUBLIC_DOMAIN";

    private const string ConnectionStringKey = "ConnectionStrings:tabormatdb";
    private const string FrontendKey = "Frontend:BaseUrl";
    private const string PublicApiKey = "PublicUrls:Api";

    /// <exception cref="InvalidOperationException"><c>DATABASE_URL</c> is used and is not a PostgreSQL URL; the message (Czech) names no part of it.</exception>
    public static void Apply(ConfigurationManager configuration)
    {
        var values = new Dictionary<string, string?>();

        var databaseUrl = configuration[DatabaseUrlKey];
        if (!string.IsNullOrWhiteSpace(databaseUrl) && !IsSet(configuration, ConnectionStringKey))
        {
            try
            {
                values[ConnectionStringKey] = PostgresUrl.ToConnectionString(databaseUrl);
            }
            catch (FormatException ex)
            {
                throw new InvalidOperationException(
                    $"Proměnná {DatabaseUrlKey} není platná adresa databáze PostgreSQL: {ex.Message}. " +
                    "Očekává se tvar postgresql://uživatel:heslo@server:5432/databáze; připojení jde zadat i proměnnou ConnectionStrings__tabormatdb.");
            }
        }

        var address = PlatformAddress(configuration);
        if (address is not null && !IsSet(configuration, FrontendKey) && !IsSet(configuration, PublicApiKey))
        {
            values[FrontendKey] = address;
            values[PublicApiKey] = address;
        }

        if (values.Count > 0)
        {
            configuration.AddInMemoryCollection(values);
        }
    }

    private static string? PlatformAddress(IConfiguration configuration)
    {
        var renderUrl = configuration[RenderExternalUrlKey]?.Trim();
        if (!string.IsNullOrEmpty(renderUrl))
        {
            return renderUrl.TrimEnd('/');
        }

        var railwayDomain = configuration[RailwayPublicDomainKey]?.Trim();
        return string.IsNullOrEmpty(railwayDomain) ? null : $"https://{railwayDomain}";
    }

    /// <summary>The source that wins for <paramref name="key"/> is not an appsettings file and its value is not blank.</summary>
    internal static bool IsSet(IConfigurationRoot configuration, string key)
    {
        foreach (var provider in configuration.Providers.Reverse())
        {
            if (provider is ChainedConfigurationProvider { Configuration: IConfigurationRoot chained })
            {
                if (HasKey(chained, key))
                {
                    return IsSet(chained, key);
                }

                continue;
            }

            if (provider.TryGet(key, out var value))
            {
                return provider is not FileConfigurationProvider && !string.IsNullOrWhiteSpace(value);
            }
        }

        return false;
    }

    private static bool HasKey(IConfigurationRoot configuration, string key) =>
        configuration.Providers.Any(p => p is ChainedConfigurationProvider { Configuration: IConfigurationRoot chained } ? HasKey(chained, key) : p.TryGet(key, out _));
}
