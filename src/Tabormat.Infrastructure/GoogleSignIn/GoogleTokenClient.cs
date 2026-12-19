using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;

namespace Tabormat.Infrastructure.GoogleSignIn;

/// <summary>
/// The one <see cref="HttpClient"/> of the sign-in with Google: the exchange of a code at the token endpoint. Not made by <c>IHttpClientFactory</c>, whose
/// defaults (the resilience of the service defaults) would repeat the POST of a code that works only once. No redirect, no cookies, no trace headers of the
/// instance, 15 seconds. The tests replace it with a client of a fake handler.
/// </summary>
public sealed record GoogleHttpClient(HttpClient Client)
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    public static GoogleHttpClient Create() => new(new HttpClient(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        ActivityHeadersPropagator = null,
        ConnectTimeout = Timeout,
        PooledConnectionLifetime = TimeSpan.FromMinutes(15),
    })
    {
        Timeout = Timeout,
    });
}

/// <summary>What the ID token of Google says about the person who signed in.</summary>
public sealed record GoogleIdentity(string Subject, string Email, bool EmailVerified, string? HostedDomain)
{
    // Who signed in never reaches a log line through a record printed whole.
    public override string ToString() => "GoogleIdentity { … }";
}

/// <summary>
/// Exchanges the code of a callback for the ID token (with the client secret and the PKCE verifier) and checks the token: the issuer is Google, the audience
/// and the authorized party are the client of the instance, it has not expired and it carries the nonce of this sign-in. The signature is not checked: the token
/// comes straight from the token endpoint over TLS, which OpenID Connect Core (3.1.3.7, point 6) accepts in its place. Nothing of the answer, the code or the
/// token is logged, only the status of a refusal.
/// </summary>
public sealed class GoogleTokenClient(GoogleHttpClient http, IOptions<GoogleSignInSettings> settings, TimeProvider time, ILogger<GoogleTokenClient> logger)
{
    /// <summary>An answer of the token endpoint is a few kilobytes; more is not Google.</summary>
    public const int MaxResponseBytes = 64 * 1024;

    /// <summary>How far the clocks of Google and of the instance may differ.</summary>
    public static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(2);

    public async Task<GoogleIdentity?> ExchangeAsync(GoogleClient client, string code, string codeVerifier, string redirectUri, string nonce, CancellationToken cancellationToken)
    {
        string? idToken;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, settings.Value.TokenEndpointOrGoogle)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "authorization_code",
                    ["code"] = code,
                    ["redirect_uri"] = redirectUri,
                    ["client_id"] = client.ClientId,
                    ["client_secret"] = client.ClientSecret,
                    ["code_verifier"] = codeVerifier,
                }),
            };
            using var response = await http.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                logger.LogWarning("Google refused the code of a sign-in: HTTP {Status}.", (int)response.StatusCode);
                return null;
            }

            if (response.Content.Headers.ContentLength > MaxResponseBytes)
            {
                logger.LogWarning("The answer of the token endpoint of Google was too long.");
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var buffer = new byte[MaxResponseBytes + 1];
            var length = 0;
            int read;
            while (length < buffer.Length && (read = await stream.ReadAsync(buffer.AsMemory(length), cancellationToken)) > 0)
            {
                length += read;
            }

            if (length > MaxResponseBytes)
            {
                logger.LogWarning("The answer of the token endpoint of Google was too long.");
                return null;
            }

            using var json = JsonDocument.Parse(buffer.AsMemory(0, length));
            idToken = json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("id_token", out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or IOException && !cancellationToken.IsCancellationRequested)
        {
            // The type only: a message of the HTTP stack may quote the address with its query.
            logger.LogWarning("The code of a sign-in with Google could not be exchanged: {Error}.", ex.GetType().Name);
            return null;
        }

        return idToken is null ? null : Validate(idToken, client.ClientId, nonce);
    }

    /// <summary>The checks of an ID token from the token endpoint (see the class); null when any of them fails, the reason in the log without the token.</summary>
    public GoogleIdentity? Validate(string idToken, string clientId, string nonce)
    {
        JsonWebToken token;
        try
        {
            token = new JsonWebToken(idToken);
        }
        catch (ArgumentException)
        {
            logger.LogWarning("The ID token of Google could not be read.");
            return null;
        }

        var now = time.GetUtcNow().UtcDateTime;
        var audiences = token.Audiences.ToList();
        var authorizedParty = Claim(token, "azp");
        string? failure =
            !settings.Value.IssuersOrGoogle.Contains(token.Issuer, StringComparer.Ordinal) ? "issuer"
            : !audiences.Contains(clientId, StringComparer.Ordinal) ? "audience"
            : (audiences.Count > 1 || authorizedParty is not null) && authorizedParty != clientId ? "authorized party"
            : token.ValidTo == DateTime.MinValue || token.ValidTo < now - ClockSkew ? "expiry"
            : token.IssuedAt > now + ClockSkew ? "issued at"
            : !string.Equals(Claim(token, "nonce"), nonce, StringComparison.Ordinal) ? "nonce"
            : string.IsNullOrEmpty(token.Subject) || token.Subject.Length > ExternalLogin.SubjectMaxLength ? "subject"
            : string.IsNullOrWhiteSpace(Claim(token, "email")) || !Claim(token, "email")!.Contains('@') || Claim(token, "email")!.Length > 254 ? "e-mail"
            : null;
        if (failure is not null)
        {
            logger.LogWarning("The ID token of Google was refused: its {Claim} does not match.", failure);
            return null;
        }

        var verified = token.TryGetPayloadValue<bool>("email_verified", out var flag) ? flag
            : string.Equals(Claim(token, "email_verified"), "true", StringComparison.OrdinalIgnoreCase);
        var domain = Claim(token, "hd");
        return new GoogleIdentity(token.Subject, Claim(token, "email")!, verified, string.IsNullOrWhiteSpace(domain) ? null : domain);
    }

    private static string? Claim(JsonWebToken token, string name) =>
        token.TryGetPayloadValue<string>(name, out var value) ? value : null;
}
