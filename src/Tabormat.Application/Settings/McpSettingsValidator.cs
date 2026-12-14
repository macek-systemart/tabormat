using System.Net;
using Microsoft.Extensions.Options;
using Tabormat.Application.Security;
using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Settings;

/// <summary>
/// Fail-fast check of the section <c>Mcp</c> at start (D-108). An allowed origin is an origin as the browser sends it: <c>https://claude.ai</c>, with no
/// path, query, fragment or user name, never a wildcard. Outside the local environments (C7) it must be https and must not be localhost. A limit is a
/// positive number (0 would refuse everything, a negative one makes the limiter throw), and the cap of clients leaves room for the clients of real use.
/// </summary>
public sealed class McpSettingsValidator(string environmentName) : IValidateOptions<McpSettings>
{
    private const int MaxLimit = 100_000;

    public ValidateOptionsResult Validate(string? name, McpSettings options)
    {
        var failures = new List<string>();

        if (options.AllowedOrigins is null)
        {
            failures.Add("Mcp:AllowedOrigins nesmí být prázdné (seznam původů prohlížeče, například https://claude.ai).");
        }
        else
        {
            foreach (var origin in options.AllowedOrigins)
            {
                if (!IsOrigin(origin, out var uri))
                {
                    failures.Add($"Mcp:AllowedOrigins: '{origin}' není původ (schéma a adresa bez cesty, například https://claude.ai).");
                }
                else if (StrictConfiguration.Applies(environmentName) && (uri.Scheme != Uri.UriSchemeHttps || uri.IsLoopback))
                {
                    failures.Add($"Mcp:AllowedOrigins: '{origin}' musí v prostředí '{environmentName}' být https a nesmí být localhost.");
                }
            }
        }

        CheckLimit(failures, nameof(McpSettings.AuthorizePermitLimit), options.AuthorizePermitLimit);
        CheckLimit(failures, nameof(McpSettings.TokenPermitLimit), options.TokenPermitLimit);
        CheckLimit(failures, nameof(McpSettings.RegisterPermitLimit), options.RegisterPermitLimit);
        CheckLimit(failures, nameof(McpSettings.RevokePermitLimit), options.RevokePermitLimit);
        CheckLimit(failures, nameof(McpSettings.LinkPermitLimit), options.LinkPermitLimit);
        CheckLimit(failures, nameof(McpSettings.ReadPermitLimit), options.ReadPermitLimit);
        CheckLimit(failures, nameof(McpSettings.WritePermitLimit), options.WritePermitLimit);
        if (options.MaxClients is < 10 or > 1_000_000)
        {
            failures.Add($"Mcp:{nameof(McpSettings.MaxClients)} musí být mezi 10 a 1000000; je {options.MaxClients}.");
        }

        if (options.LinkMaxOpens is < 1 or > 100)
        {
            failures.Add($"Mcp:{nameof(McpSettings.LinkMaxOpens)} musí být mezi 1 a 100; je {options.LinkMaxOpens}.");
        }

        if (options.MaxGrantsPerUser is < 1 or > 1000)
        {
            failures.Add($"Mcp:{nameof(McpSettings.MaxGrantsPerUser)} musí být mezi 1 a 1000; je {options.MaxGrantsPerUser}.");
        }

        // The inbox actions take at most InboxBulkRequest.MaxIds identifiers whatever this says (the service answers more with an error of its own), so a cap above it would
        // promise what the tool cannot do: one place of truth, the limit of the DTO.
        if (options.MaxBulkTargets < 1 || options.MaxBulkTargets > InboxBulkRequest.MaxIds)
        {
            failures.Add($"Mcp:{nameof(McpSettings.MaxBulkTargets)} musí být mezi 1 a {InboxBulkRequest.MaxIds}; je {options.MaxBulkTargets}.");
        }

        CheckLimit(failures, nameof(McpSettings.EmailEffectsPerUserPerHour), options.EmailEffectsPerUserPerHour);
        CheckLimit(failures, nameof(McpSettings.NewClientsPerNetworkPerHour), options.NewClientsPerNetworkPerHour);
        CheckLimit(failures, nameof(McpSettings.OpenRequestsPerNetwork), options.OpenRequestsPerNetwork);
        CheckLimit(failures, nameof(McpSettings.FailedAuthPerNetworkPerMinute), options.FailedAuthPerNetworkPerMinute);
        if (options.TrustedNetworkFactor is < 1 or > 100)
        {
            failures.Add($"Mcp:{nameof(McpSettings.TrustedNetworkFactor)} musí být mezi 1 a 100; je {options.TrustedNetworkFactor}.");
        }

        CheckRedirects(failures, nameof(McpSettings.RedirectUris), options.RedirectUris, prefix: false);
        CheckRedirects(failures, nameof(McpSettings.RedirectUriPrefixes), options.RedirectUriPrefixes, prefix: true);
        CheckVerifiedHosts(failures, options.VerifiedClientHosts);
        CheckTrustedLinkHosts(failures, options.TrustedLinkHosts);
        CheckTrustedNetworks(failures, options.TrustedNetworks);

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    /// <summary>The most entries of <see cref="McpSettings.RedirectUris"/> and of <see cref="McpSettings.RedirectUriPrefixes"/> each.</summary>
    public const int MaxRedirectEntries = 20;

    // The redirect addresses (and prefixes) of the trusted clients (D-108): an absolute https address in the one form a client sends it, since the policy compares
    // strings. So only the characters the policy accepts at all (no space, backslash, percent sign, query or fragment), the canonical form of the address (a lower
    // case host without a closing dot, no spelled-out default port), no other port, no user name, no empty or dot segment; a prefix ends with a slash, so what
    // follows it is a segment of its own.
    private static void CheckRedirects(List<string> failures, string key, string[]? entries, bool prefix)
    {
        if (entries is null)
        {
            failures.Add($"Mcp:{key} nesmí být null (může to být prázdný seznam).");
            return;
        }

        if (entries.Length > MaxRedirectEntries)
        {
            failures.Add($"Mcp:{key} smí mít nejvýš {MaxRedirectEntries} položek; má {entries.Length}.");
        }

        foreach (var entry in entries)
        {
            if (!IsRedirectAddress(entry))
            {
                failures.Add($"Mcp:{key}: '{entry}' není adresa pro návrat (absolutní https v kanonickém tvaru, nejvýš {OAuthRedirectUriPolicy.MaxLength} znaků ASCII, "
                    + "bez mezer, \\, %, ?, #, jména uživatele, jiného portu a prázdných či tečkových segmentů).");
            }
            else if (prefix && !entry.EndsWith('/'))
            {
                failures.Add($"Mcp:{key}: '{entry}' musí končit lomítkem (za předponou následuje jeden segment cesty).");
            }
        }
    }

    /// <summary>An entry the redirect policy can match: see <see cref="CheckRedirects"/>.</summary>
    public static bool IsRedirectAddress(string? value) =>
        OAuthRedirectUriPolicy.HasSafeCharacters(value)
        && Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.AbsoluteUri == value
        && !uri.Host.EndsWith('.')
        && uri.IsDefaultPort
        && uri.UserInfo.Length == 0
        && OAuthRedirectUriPolicy.IsCleanPath(uri.AbsolutePath);

    // A host, not an address: no scheme, port, path or wildcard, so the exact match with the host of a client_id means what it says.
    private static void CheckVerifiedHosts(List<string> failures, string[]? hosts)
    {
        if (hosts is null)
        {
            failures.Add("Mcp:VerifiedClientHosts nesmí být prázdné (může to být prázdný seznam, nikoli null).");
            return;
        }

        foreach (var host in hosts)
        {
            if (!IsHost(host))
            {
                failures.Add($"Mcp:VerifiedClientHosts: '{host}' není název hostitele (malá písmena, tečky, bez schématu, portu, cesty a hvězdičky).");
            }
        }
    }

    // The same shape as the verified hosts, for the sites a text of an AI may link to (R3).
    private static void CheckTrustedLinkHosts(List<string> failures, string[]? hosts)
    {
        if (hosts is null)
        {
            failures.Add("Mcp:TrustedLinkHosts nesmí být prázdné (může to být prázdný seznam, nikoli null).");
            return;
        }

        foreach (var host in hosts)
        {
            if (!IsHost(host))
            {
                failures.Add($"Mcp:TrustedLinkHosts: '{host}' není název hostitele (malá písmena, tečky, bez schématu, portu, cesty a hvězdičky).");
            }
        }
    }

    private static void CheckTrustedNetworks(List<string> failures, string[]? networks)
    {
        if (networks is null)
        {
            failures.Add("Mcp:TrustedNetworks nesmí být null (může to být prázdný seznam).");
            return;
        }

        foreach (var network in networks)
        {
            if (!IPNetwork.TryParse(network, out _))
            {
                failures.Add($"Mcp:TrustedNetworks: '{network}' není síť v zápisu CIDR (například 203.0.113.0/24).");
            }
        }
    }

    /// <summary>A lower-case DNS name: labels of letters, digits and hyphens, at least one dot, nothing else.</summary>
    public static bool IsHost(string? value) =>
        !string.IsNullOrEmpty(value) && value.Length <= 253 && value.Contains('.') && value == value.ToLowerInvariant()
        && value.Split('.').All(label => label.Length is > 0 and <= 63 && label[0] != '-' && label[^1] != '-' && label.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-'));

    private static void CheckLimit(List<string> failures, string key, int value)
    {
        if (value is < 1 or > MaxLimit)
        {
            failures.Add($"Mcp:{key} musí být mezi 1 a {MaxLimit}; je {value}.");
        }
    }

    /// <summary>The value is an origin as <c>Origin</c> carries it: absolute http or https, no user name, path (but a slash), query or fragment.</summary>
    public static bool IsOrigin(string? value, out Uri uri)
    {
        uri = null!;
        if (string.IsNullOrWhiteSpace(value) || value != value.Trim() || value.EndsWith('/')
            || !Uri.TryCreate(value, UriKind.Absolute, out var parsed)
            || parsed.Scheme is not ("http" or "https")
            || parsed.UserInfo.Length > 0 || parsed.Query.Length > 0 || parsed.Fragment.Length > 0 || parsed.AbsolutePath != "/")
        {
            return false;
        }

        uri = parsed;
        return true;
    }
}
