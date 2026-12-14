using System.Net;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Tabormat.Application.Security;
using Tabormat.Domain.Entities;

namespace Tabormat.Infrastructure.OAuth;

/// <summary>What a client ID metadata document says about the client, after every check (<see cref="ClientMetadataFetcher"/>).</summary>
public sealed record ClientMetadata(string ClientId, string Name, string? ClientUri, string[] RedirectUris);

/// <summary>Why a client ID metadata document could not be used: whether another try later could succeed decides if an older copy may serve meanwhile.</summary>
public enum ClientMetadataFailure
{
    None,

    /// <summary>The host could not be asked or did not answer properly right now: no connection, a timeout, a status of 5xx or 429, a body that broke off. A later try may work.</summary>
    Unavailable,

    /// <summary>The host answered and the answer is no good (a status of 4xx, not JSON, too big, a document that is wrong or names another client), or the address is not allowed.</summary>
    Rejected
}

/// <summary>The outcome of a download of a client ID metadata document: the checked document, or the kind of the failure.</summary>
public sealed record ClientMetadataFetch(ClientMetadata? Metadata, ClientMetadataFailure Failure)
{
    public static ClientMetadataFetch Fetched(ClientMetadata metadata) => new(metadata, ClientMetadataFailure.None);

    public static ClientMetadataFetch Unavailable() => new(null, ClientMetadataFailure.Unavailable);

    public static ClientMetadataFetch Rejected() => new(null, ClientMetadataFailure.Rejected);
}

/// <summary>
/// The one <see cref="HttpClient"/> that downloads client ID metadata documents. It is not made by <c>IHttpClientFactory</c> on purpose: the defaults of the
/// factory (retries, a circuit breaker, service discovery) would repeat a request to a host an anonymous caller named, and the handler here must be exactly
/// the guarded one (<see cref="MetadataConnectGuard"/>). The tests replace it with a client of a fake handler.
/// </summary>
public sealed record ClientMetadataHttpClient(HttpClient Client)
{
    /// <summary>A client whose connections go through <paramref name="guard"/>: no redirect, no proxy, no cookies, 5 seconds.</summary>
    public static ClientMetadataHttpClient Create(MetadataConnectGuard guard) => new(new HttpClient(CreateHandler(guard))
    {
        Timeout = ClientMetadataFetcher.Timeout,
    });

    /// <summary>
    /// The handler of <see cref="Create"/>. The check of the certificate fetches nothing: a certificate can name URLs of its own (AIA, CRL, OCSP) and the
    /// chain builder would fetch them past the guard, so the host must send its whole chain (the same rule as the clients of the mail servers).
    /// </summary>
    internal static SocketsHttpHandler CreateHandler(MetadataConnectGuard guard) => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        ConnectTimeout = ClientMetadataFetcher.Timeout,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        ConnectCallback = guard.ConnectAsync,
        SslOptions = new SslClientAuthenticationOptions
        {
            CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
            CertificateChainPolicy = new X509ChainPolicy
            {
                DisableCertificateDownloads = true,
                RevocationMode = X509RevocationMode.NoCheck,
            },
        },
    };
}

/// <summary>Downloads and checks a client ID metadata document; the interface lets the tests answer without a network.</summary>
public interface IClientMetadataFetcher
{
    /// <summary>The checked document of the client, or the kind of the failure when the address is not acceptable or the document is missing, too big, slow or wrong.</summary>
    Task<ClientMetadataFetch> FetchAsync(string clientIdUrl, CancellationToken cancellationToken);
}

/// <summary>
/// The download of a client ID metadata document (CIMD, D-108): the <c>client_id</c> is an https address and the document at it describes the client.
/// The address is attacker-controlled input of an anonymous endpoint, so: https on the default port only, no user name or fragment or dot segment, no IP
/// literal; no redirect, no proxy; the connection is made by <see cref="MetadataConnectGuard"/> to a checked public address; 5 seconds for everything;
/// at most 64 KB; the media type is <c>application/json</c>; the document names itself (<c>client_id</c> equals the address), asks for no client
/// authentication and lists only redirect addresses of the allowlist. Failures are not cached; what is cached (24 hours) is kept by the registry, which
/// uses the kind of a failure (<see cref="ClientMetadataFailure"/>) to decide whether an older copy may serve.
/// </summary>
public sealed class ClientMetadataFetcher(
    ClientMetadataHttpClient httpClient, OAuthRedirectUriPolicy redirects, TimeProvider time, ILogger<ClientMetadataFetcher> logger) : IClientMetadataFetcher
{
    public const int MaxBytes = 64 * 1024;
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    public static bool IsAcceptableClientIdUrl(string? value, out Uri uri)
    {
        uri = null!;
        if (string.IsNullOrEmpty(value) || value.Length > OAuthClient.ClientIdMaxLength || value.Any(c => c <= ' ' || c > '~' || c is '\\')
            || !Uri.TryCreate(value, UriKind.Absolute, out var parsed)
            // The address is its own canonical form: the Uri class lowercases the host, drops a default port and a dot segment and decodes %2e%2e, so a
            // client_id that differs from it is one more spelling of an address that the document would name differently. It keeps the closing dot of a host
            // as it is (the same host, another spelling, and another host for the list of verified vendors), so that one is refused by itself.
            || parsed.AbsoluteUri != value
            || parsed.Host.EndsWith('.')
            || parsed.Scheme != Uri.UriSchemeHttps
            || !parsed.IsDefaultPort
            || parsed.HostNameType != UriHostNameType.Dns
            || parsed.UserInfo.Length > 0
            || parsed.Fragment.Length > 0
            || parsed.AbsolutePath == "/"
            // The Uri class normalizes dot segments away, so the raw text is inspected (draft-ietf-oauth-client-id-metadata-document).
            || value.Split('?')[0].Split('/').Any(segment => segment is "." or ".."))
        {
            return false;
        }

        uri = parsed;
        return true;
    }

    public async Task<ClientMetadataFetch> FetchAsync(string clientIdUrl, CancellationToken cancellationToken)
    {
        if (!IsAcceptableClientIdUrl(clientIdUrl, out var uri))
        {
            return Failed(clientIdUrl, ClientMetadataFailure.Rejected, "not an acceptable address");
        }

        // The deadline is the clock of the application (TimeProvider), not a timer of its own, so a test moves it with the clock it already controls.
        using var deadline = new CancellationTokenSource(Timeout, time);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Accept.ParseAdd("application/json");
            using var response = await httpClient.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                // A server that is broken or busy may be well in a minute; one that says no (404, 410, a redirect, 403) is not asked again to change its mind.
                var transient = (int)response.StatusCode >= 500 || response.StatusCode == HttpStatusCode.TooManyRequests;
                return Failed(clientIdUrl, transient ? ClientMetadataFailure.Unavailable : ClientMetadataFailure.Rejected, $"status {(int)response.StatusCode}");
            }

            if (response.Content.Headers.ContentType?.MediaType != "application/json")
            {
                return Failed(clientIdUrl, ClientMetadataFailure.Rejected, "not application/json");
            }

            if (response.Content.Headers.ContentLength > MaxBytes)
            {
                return Failed(clientIdUrl, ClientMetadataFailure.Rejected, "too big");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            return await BoundedBody.ReadAsync(stream, MaxBytes, timeout.Token) is { } body
                ? Parse(clientIdUrl, body, redirects) is { } metadata
                    ? ClientMetadataFetch.Fetched(metadata)
                    : Failed(clientIdUrl, ClientMetadataFailure.Rejected, "invalid document")
                : Failed(clientIdUrl, ClientMetadataFailure.Rejected, "too big");
        }
        catch (HttpRequestException ex)
        {
            return IsBlocked(ex)
                ? Failed(clientIdUrl, ClientMetadataFailure.Rejected, "not allowed")
                : Failed(clientIdUrl, ClientMetadataFailure.Unavailable, "not reachable");
        }
        catch (IOException)
        {
            // A body that broke off or a chunked body that does not parse (HttpIOException is an IOException): the host answered, badly, once.
            return Failed(clientIdUrl, ClientMetadataFailure.Unavailable, "the connection broke");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Failed(clientIdUrl, ClientMetadataFailure.Unavailable, "timeout");
        }
        catch (JsonException)
        {
            return Failed(clientIdUrl, ClientMetadataFailure.Rejected, "not JSON");
        }
    }

    /// <summary>The handler wraps what the connect callback throws, so the guard's refusal is looked for along the inner exceptions.</summary>
    private static bool IsBlocked(Exception exception)
    {
        for (var inner = exception; inner is not null; inner = inner.InnerException)
        {
            if (inner is ClientMetadataBlockedException)
            {
                return true;
            }
        }

        return false;
    }

    private ClientMetadataFetch Failed(string clientIdUrl, ClientMetadataFailure failure, string reason)
    {
        logger.LogInformation("The client metadata document {ClientId} was refused ({Failure}): {Reason}.", clientIdUrl, failure, reason);
        return new ClientMetadataFetch(null, failure);
    }

    /// <summary>
    /// Checks the document against the allowlist of redirect addresses of this instance (<paramref name="redirects"/>) and keeps what the registry stores; null when
    /// anything is wrong. Exposed for the tests of the rules.
    /// </summary>
    internal static ClientMetadata? Parse(string clientIdUrl, byte[] json, OAuthRedirectUriPolicy redirects)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("client_id", out var id) || id.ValueKind != JsonValueKind.String || id.GetString() != clientIdUrl
            || !root.TryGetProperty("redirect_uris", out var uris) || uris.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        // A public client only: no secret, no key to authenticate with, and no method but "none".
        if (root.TryGetProperty("token_endpoint_auth_method", out var method) && (method.ValueKind != JsonValueKind.String || method.GetString() != "none"))
        {
            return null;
        }

        if (root.TryGetProperty("client_secret", out _) || root.TryGetProperty("jwks", out _) || root.TryGetProperty("jwks_uri", out _))
        {
            return null;
        }

        var redirectUris = uris.EnumerateArray().Select(u => u.ValueKind == JsonValueKind.String ? u.GetString() : null).ToList();
        if (redirectUris.Count is 0 or > OAuthRedirectUriPolicy.MaxRedirectUris || redirectUris.Any(u => !redirects.IsAllowed(u)))
        {
            return null;
        }

        var name = root.TryGetProperty("client_name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
        var clientUri = root.TryGetProperty("client_uri", out var cu) && cu.ValueKind == JsonValueKind.String ? cu.GetString() : null;
        return new ClientMetadata(
            clientIdUrl,
            OAuthClientText.CleanName(name, OAuthClient.NameMaxLength),
            OAuthClientText.CleanClientUri(clientUri, OAuthClient.UriMaxLength),
            [.. redirectUris.Distinct(StringComparer.Ordinal)!]);
    }
}
