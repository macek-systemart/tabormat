using System.Globalization;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.OAuth;

namespace Tabormat.Api.Mcp;

/// <summary>
/// The authentication scheme of <c>/mcp</c> (D-108): an opaque access token (<c>tmat_…</c>) in <c>Authorization: Bearer</c>, looked up by its SHA-256 and
/// valid only while its grant is (<see cref="IMcpGrantService.ValidateAccessTokenAsync"/>). A value of another shape, such as a JWT of the SPA, is refused
/// before any lookup. A request without a token is challenged the way RFC 9728 / RFC 6750 want it (<c>resource_metadata</c> and the scope), which is
/// how a client finds the authorization server; a token that does not work adds <c>error="invalid_token"</c>; a token whose grant is too narrow for the
/// tool is answered <c>403</c> with <c>error="insufficient_scope"</c> (<see cref="McpGuardMiddleware"/>), so the client can ask for more.
/// <para>
/// A token that does not exist is what a guess looks like, and a guess costs a lookup by hash. The network pays for it: the budget of failing tokens
/// (<see cref="OAuthNetworkBudget.FailedAuth"/>) is charged only after the lookup and only for a token that is <i>unknown</i>, so a valid token is never
/// counted and never refused by it, and neither is an expired one (routine before a refresh). The request that fails over the budget is answered
/// <c>429</c> instead of <c>401</c>.
/// </para>
/// </summary>
public sealed class McpBearerHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IMcpGrantService grants,
    OAuthUrls urls,
    OAuthNetworkBudget budget,
    IOptions<McpSettings> settings) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    private const string BearerPrefix = "Bearer ";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var headers = Request.Headers.Authorization;
        if (headers.Count == 0)
        {
            return AuthenticateResult.NoResult();
        }

        if (headers.Count > 1)
        {
            Context.Items[McpAuth.AuthErrorItem] = "invalid_request";
            return AuthenticateResult.Fail("More than one Authorization header.");
        }

        var header = headers[0];
        if (header is null || !header.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            // Another scheme (Basic, …): not a credential of this one, and not an error of a token either.
            return AuthenticateResult.NoResult();
        }

        var token = header[BearerPrefix.Length..].Trim();

        // A value of the wrong shape cannot be a token of ours: refused without a lookup, and not counted (it costs nothing and guesses nothing).
        var check = OAuthTokens.IsAccessTokenShape(token) ? await grants.ValidateAccessTokenAsync(token, Context.RequestAborted) : default;
        if (check.Info is not { } info)
        {
            if (check.Status == McpTokenStatus.Unknown && !budget.TryCharge(
                    OAuthNetworkBudget.FailedAuth, Context.Connection.RemoteIpAddress, settings.Value.FailedAuthPerNetworkPerMinute, TimeSpan.FromMinutes(1), out var retryAfter))
            {
                Context.Items[McpAuth.RateLimitedItem] = retryAfter;
                return AuthenticateResult.Fail("Too many tokens that do not exist from this network.");
            }

            // No reason is given beyond the code: a probe learns nothing about whether a token existed, expired or was revoked.
            Context.Items[McpAuth.AuthErrorItem] = "invalid_token";
            return AuthenticateResult.Fail("Not a valid MCP access token.");
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, info.UserId.ToString()),
            new(ClaimTypes.Role, info.Role.ToString()),
            new(McpAuth.ClientIdClaim, info.ClientId),
            new(McpAuth.GrantIdClaim, info.GrantId.ToString()),
        };
        claims.AddRange(info.Scopes.Select(scope => new Claim(McpAuth.ScopeClaim, scope)));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name));
    }

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        if (Context.Items.TryGetValue(McpAuth.RateLimitedItem, out var limited) && limited is TimeSpan retryAfter)
        {
            Response.StatusCode = StatusCodes.Status429TooManyRequests;
            Response.Headers.RetryAfter = Math.Ceiling(retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
            await Response.WriteAsJsonAsync(new { error = "rate_limited", error_description = "Too many requests with a token that does not exist. Try again later." }, Context.RequestAborted);
            return;
        }

        Response.StatusCode = StatusCodes.Status401Unauthorized;
        var challenge = $"Bearer resource_metadata=\"{urls.ProtectedResourceMetadata}\", scope=\"{McpScopes.Read}\"";
        if (Context.Items.TryGetValue(McpAuth.AuthErrorItem, out var error) && error is string code)
        {
            challenge += $", error=\"{code}\"";
        }

        Response.Headers.Append(HeaderNames.WWWAuthenticate, challenge);
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        var scope = Context.Items.TryGetValue(McpAuth.RequiredScopeItem, out var required) && required is string value ? value : McpScopes.Read;
        Response.Headers.Append(HeaderNames.WWWAuthenticate,
            $"Bearer error=\"insufficient_scope\", scope=\"{scope}\", resource_metadata=\"{urls.ProtectedResourceMetadata}\"");
        return Task.CompletedTask;
    }
}
