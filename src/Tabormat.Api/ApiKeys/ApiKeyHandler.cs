using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.ApiKeys;

/// <summary>
/// The authentication scheme of a key of the REST API (<see cref="ApiKeyAuth"/>): the key is looked up by its SHA-256 and works only while it and its account do
/// (<see cref="IApiKeyService.ValidateAsync"/>). The principal is the organizer who made it, with the same claims as his JWT, so the policies and the ownership rules of the services hold without a change;
/// what the key may reach is decided after it by <see cref="ApiKeyGuardMiddleware"/>.
/// </summary>
public sealed class ApiKeyHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, IApiKeyService keys)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (ApiKeyAuth.KeyOf(Request) is not { } key || await keys.ValidateAsync(key, Context.RequestAborted) is not { } info)
        {
            // One reason for all: a probe learns nothing about whether a key existed, expired or was revoked.
            return AuthenticateResult.Fail("Not a valid API key.");
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, info.UserId.ToString()),
            new(ClaimTypes.Email, info.Email),
            new(ClaimTypes.Role, nameof(UserRole.Organizer)),
            new(ApiKeyAuth.KeyIdClaim, info.KeyId.ToString()),
            new(ApiKeyAuth.AccessClaim, info.Access.ToString()),
            new(ApiKeyAuth.SensitiveDataClaim, info.SensitiveData ? bool.TrueString : bool.FalseString),
        };
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name)), Scheme.Name));
    }
}
