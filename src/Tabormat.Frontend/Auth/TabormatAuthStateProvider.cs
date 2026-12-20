using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Tabormat.Frontend.Services;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.JSInterop;

namespace Tabormat.Frontend.Auth;

public class TabormatAuthStateProvider : AuthenticationStateProvider
{
    private const string TokenKey = "authToken";
    private const string RefreshTokenKey = "refreshToken";

    private readonly IBrowserStorage _localStorage;
    private readonly IConsentRequestStash _consentRequestStash;

    public TabormatAuthStateProvider(IBrowserStorage localStorage, IConsentRequestStash consentRequestStash)
    {
        _localStorage = localStorage;
        _consentRequestStash = consentRequestStash;
    }

    public override async Task<AuthenticationState> GetAuthenticationStateAsync()
    {
        var token = await _localStorage.GetAsync(TokenKey);

        if (string.IsNullOrWhiteSpace(token))
        {
            return new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity()));
        }

        var claims = ParseClaimsFromJwt(token);
        if (claims == null)
        {
            return new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity()));
        }

        var identity = new ClaimsIdentity(claims, "jwt");
        var user = new ClaimsPrincipal(identity);
        return new AuthenticationState(user);
    }

    public async Task LoginAsync(LoginResponse loginResponse)
    {
        await _localStorage.SetAsync(TokenKey, loginResponse.Token);
        await _localStorage.SetAsync(RefreshTokenKey, loginResponse.RefreshToken);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, loginResponse.UserId.ToString()),
            new(ClaimTypes.Email, loginResponse.Email),
            new(ClaimTypes.Role, loginResponse.Role.ToString())
        };

        if (loginResponse.OrganizerId.HasValue)
        {
            claims.Add(new Claim("organizerId", loginResponse.OrganizerId.Value.ToString()));
        }

        if (loginResponse.TeamRole is { } teamRole)
        {
            claims.Add(new Claim("teamRole", teamRole.ToString()));
        }

        if (!string.IsNullOrWhiteSpace(loginResponse.FullName))
        {
            claims.Add(new Claim("fullName", loginResponse.FullName));
        }

        var identity = new ClaimsIdentity(claims, "jwt");
        var user = new ClaimsPrincipal(identity);

        NotifyAuthenticationStateChanged(Task.FromResult(new AuthenticationState(user)));
    }

    public async Task LogoutAsync()
    {
        await _localStorage.RemoveAsync(TokenKey);
        await _localStorage.RemoveAsync(RefreshTokenKey);

        // The open consent request of this tab (D-118, D-119) belongs to the user who started it: a session that ends, by the user's own logout or because it
        // could no longer be refreshed, takes it along, so whoever signs in next in this tab does not inherit an unanswered request. Best effort: a script that is
        // not there must not keep the session from ending.
        try
        {
            await _consentRequestStash.ClearAsync();
        }
        catch (JSException)
        {
        }

        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());
        NotifyAuthenticationStateChanged(Task.FromResult(new AuthenticationState(anonymous)));
    }

    public async Task<string?> GetTokenAsync()
    {
        var token = await _localStorage.GetAsync(TokenKey);
        return string.IsNullOrWhiteSpace(token) ? null : token;
    }

    public async Task<string?> GetRefreshTokenAsync()
    {
        var token = await _localStorage.GetAsync(RefreshTokenKey);
        return string.IsNullOrWhiteSpace(token) ? null : token;
    }

    public async Task UpdateTokensAsync(string token, string refreshToken)
    {
        await _localStorage.SetAsync(TokenKey, token);
        await _localStorage.SetAsync(RefreshTokenKey, refreshToken);
    }

    // A role unknown to this client must not open the owner's menu.
    public static TeamRole? TeamRoleOf(ClaimsPrincipal user) => user.FindFirst("teamRole")?.Value switch
    {
        null => null,
        nameof(TeamRole.Leader) => TeamRole.Leader,
        _ => TeamRole.Viewer
    };

    private static List<Claim>? ParseClaimsFromJwt(string token)
    {
        try
        {
            var handler = new JwtSecurityTokenHandler();

            if (!handler.CanReadToken(token))
                return null;

            var jwtToken = handler.ReadJwtToken(token);
            var claims = new List<Claim>();

            // Map standard JWT claims to ClaimTypes
            var nameId = jwtToken.Claims.FirstOrDefault(c =>
                c.Type == JwtRegisteredClaimNames.Sub || c.Type == ClaimTypes.NameIdentifier);
            if (nameId != null)
                claims.Add(new Claim(ClaimTypes.NameIdentifier, nameId.Value));

            var email = jwtToken.Claims.FirstOrDefault(c =>
                c.Type == JwtRegisteredClaimNames.Email || c.Type == ClaimTypes.Email);
            if (email != null)
                claims.Add(new Claim(ClaimTypes.Email, email.Value));

            // Role can be in multiple claim types
            var role = jwtToken.Claims.FirstOrDefault(c =>
                c.Type == ClaimTypes.Role || c.Type == "role");
            if (role != null)
                claims.Add(new Claim(ClaimTypes.Role, role.Value));

            // OrganizerId custom claim
            var organizerId = jwtToken.Claims.FirstOrDefault(c => c.Type == "organizerId");
            if (organizerId != null)
                claims.Add(new Claim("organizerId", organizerId.Value));

            if (jwtToken.Claims.FirstOrDefault(c => c.Type == "teamRole") is { } teamRole)
                claims.Add(teamRole);

            // FullName custom claim
            var fullName = jwtToken.Claims.FirstOrDefault(c => c.Type == "fullName");
            if (fullName != null)
                claims.Add(new Claim("fullName", fullName.Value));

            return claims;
        }
        catch
        {
            // A stored token that cannot be read is no session: the caller answers "not signed in".
            return null;
        }
    }
}
