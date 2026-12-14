using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;

namespace Tabormat.Infrastructure.OAuth;

public enum AuthorizeOutcome
{
    /// <summary>The request is stored; the browser goes to the consent page of the SPA.</summary>
    ConsentRequired,

    /// <summary>The client or the redirect address is not trusted, so nothing is redirected (RFC 6749 §4.1.2.1): a page for the user, status 400.</summary>
    ErrorPage,

    /// <summary>The client and the redirect address are trusted and the request is wrong: back to the client with <c>error</c>, <c>state</c> and <c>iss</c>.</summary>
    ErrorRedirect
}

public sealed record AuthorizeResult(
    AuthorizeOutcome Outcome,
    string? RequestId = null,
    string? RedirectUri = null,
    string? State = null,
    string? Error = null,
    string? Description = null);

/// <summary>
/// The parameters of <c>GET /oauth/authorize</c>. A parameter that appeared more than once is passed as null (and <see cref="Repeated"/> is set), because
/// a request that says two things about one parameter is not understood the same way by every party (RFC 6749 §3.1). <see cref="Network"/> is the address the
/// request came from, whose network pays for a new client and for the request it leaves open.
/// </summary>
public sealed record AuthorizeInput(
    string? ClientId,
    string? RedirectUri,
    string? ResponseType,
    string? CodeChallenge,
    string? CodeChallengeMethod,
    string? Scope,
    string? State,
    IReadOnlyList<string> Resources,
    bool Repeated,
    IPAddress? Network = null);

/// <summary>
/// The authorization endpoint of the OAuth sign-in (D-108): checks the request, stores it for ten minutes and hands the user over to the SPA, where a
/// signed-in user decides (<see cref="OAuthConsentService"/>). The order of the checks is the one of RFC 6749 §4.1.2.1: what is wrong before the client and
/// its redirect address are known to be right is never redirected (an attacker would turn the server into an open redirect), the rest is.
/// </summary>
public sealed class OAuthAuthorizationService(
    TabormatDbContext db,
    OAuthClientRegistry clients,
    OAuthUrls urls,
    OAuthNetworkBudget budget,
    OAuthRedirectUriPolicy redirects,
    TimeProvider time,
    IOptions<McpSettings> settings,
    ILogger<OAuthAuthorizationService> logger)
{
    /// <summary>The table of the clients is full (<c>Mcp:MaxClients</c>): the page says it of the installation, which is what the person connects to.</summary>
    public const string CapacityReachedText = "Další novou aplikaci teď nejde připojit. Zkuste to prosím později.";

    public async Task<AuthorizeResult> AuthorizeAsync(AuthorizeInput input, CancellationToken cancellationToken)
    {
        if (input.ClientId is null)
        {
            return Page("Chybí identifikace aplikace (client_id).");
        }

        var lookup = await clients.FindAsync(input.ClientId, input.Network, cancellationToken);
        if (lookup.Status == ClientLookupStatus.CapacityReached)
        {
            return Page(CapacityReachedText);
        }

        if (lookup.Status == ClientLookupStatus.NetworkLimited)
        {
            return Page("Z vaší sítě přišlo příliš mnoho nových aplikací. Zkuste to prosím později.");
        }

        if (lookup.Client is not { } client)
        {
            return Page("Aplikace není známá, nebo se nepodařilo stáhnout její popis.");
        }

        // The redirect address must be the one the client registered (a loopback one with any port, RFC 8252 §7.3), and it must still be on the allowlist:
        // the operator may have narrowed the list (Mcp:RedirectUris, …) since the registration, and a registration made before must not outlive it.
        if (input.RedirectUri is null || !client.RedirectUris.Any(registered => redirects.Matches(registered, input.RedirectUri))
            || !redirects.IsAllowed(input.RedirectUri))
        {
            return Page("Adresa pro návrat není u této aplikace povolená.");
        }

        AuthorizeResult Fail(string error, string description, bool withState = true) =>
            new(AuthorizeOutcome.ErrorRedirect, RedirectUri: input.RedirectUri, State: withState ? input.State : null, Error: error, Description: description);

        if (input.State is { Length: > OAuthAuthorizationRequest.StateMaxLength })
        {
            return Fail("invalid_request", "The state parameter is too long.", withState: false);
        }

        if (input.Repeated)
        {
            return Fail("invalid_request", "A parameter was sent more than once.");
        }

        if (input.ResponseType != "code")
        {
            return Fail("unsupported_response_type", "Only response_type=code is supported.");
        }

        if (input.CodeChallengeMethod != "S256" || !OAuthTokens.IsValidChallenge(input.CodeChallenge))
        {
            return Fail("invalid_request", "PKCE with code_challenge_method=S256 and a code_challenge of 43 base64url characters is required.");
        }

        if (input.Resources.Count > 1 || (input.Resources.Count == 1 && !urls.IsOurResource(input.Resources[0])))
        {
            return Fail("invalid_target", "The resource is not this server.");
        }

        // offline_access is accepted and dropped: a refresh token is always issued. Without a scope the client gets the read access.
        var scopes = McpScopes.Split(input.Scope).Where(s => s != McpScopes.OfflineAccess).ToList();
        if (scopes.Any(s => !McpScopes.Resource.Contains(s, StringComparer.Ordinal)) || (input.Scope?.Length ?? 0) > OAuthAuthorizationRequest.ScopesMaxLength)
        {
            return Fail("invalid_scope", "Unknown scope.");
        }

        if (scopes.Count == 0)
        {
            scopes.Add(McpScopes.Read);
        }

        // The request is stored for ten minutes; one network leaves only so many open. Charged here, after every check, so a wrong request costs nothing.
        if (!budget.TryCharge(OAuthNetworkBudget.OpenRequests, input.Network, settings.Value.OpenRequestsPerNetwork, OAuthAuthorizationRequest.Lifetime, out _))
        {
            logger.LogWarning("An OAuth authorization was refused: its network has {Limit} requests open.", settings.Value.OpenRequestsPerNetwork);
            return Fail("temporarily_unavailable", "Too many authorization requests are open from this network. Try again later.");
        }

        var now = time.GetUtcNow().UtcDateTime;
        var requestId = OAuthTokens.NewRequestId();
        db.OAuthAuthorizationRequests.Add(new OAuthAuthorizationRequest
        {
            Id = Guid.NewGuid(),
            IdHash = OAuthTokens.Hash(requestId),
            ClientId = client.ClientId,
            RedirectUri = input.RedirectUri,
            State = input.State,
            CodeChallenge = input.CodeChallenge!,
            Scopes = string.Join(' ', scopes),
            CreatedAt = now,
            ExpiresAt = now + OAuthAuthorizationRequest.Lifetime,
        });
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("OAuth authorization of client {ClientId} waits for the consent of a user.", client.ClientId);
        return new AuthorizeResult(AuthorizeOutcome.ConsentRequired, RequestId: requestId);
    }

    private static AuthorizeResult Page(string description) =>
        new(AuthorizeOutcome.ErrorPage, Error: "invalid_request", Description: description);
}
