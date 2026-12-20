using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Tabormat.Application.Authorization.Requirements;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.Enums;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Tabormat.Infrastructure.Services;

public class JwtService : IJwtService
{
    /// <summary>
    /// Claim s <see cref="User.SecurityStamp"/>. JwtBearer OnTokenValidated ho porovná s databází, takže access token
    /// přestane platit po změně nebo resetu hesla; token bez něj se odmítne.
    /// </summary>
    public const string SecurityStampClaim = "sstamp";

    /// <summary>
    /// Claim <c>auth_time</c> (OpenID Connect, seconds since 1970): when the user entered the password this token follows from. A login, the verification of
    /// an e-mail and a change of the password set it; a renewal by a refresh token does not, so a token without it is an old authentication, however young it is.
    /// </summary>
    public const string AuthTimeClaim = "auth_time";

    private readonly JwtSettings _jwtSettings;

    public JwtService(IOptions<JwtSettings> jwtSettings)
    {
        _jwtSettings = jwtSettings.Value;
    }

    public string GenerateToken(User user, Guid? organizerId = null, string? fullName = null, DateTime? authenticatedAt = null, TeamRole? teamRole = null)
    {
        if (user == null)
        {
            throw new ArgumentNullException(nameof(user));
        }

        var securityKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwtSettings.SecretKey));
        var credentials = new SigningCredentials(securityKey, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, user.Email),
            new(ClaimTypes.Role, user.Role.ToString()),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new(SecurityStampClaim, user.SecurityStamp.ToString())
        };

        if (authenticatedAt is { } at)
        {
            claims.Add(new Claim(AuthTimeClaim, new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc)).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture), ClaimValueTypes.Integer64));
        }

        if (organizerId.HasValue)
        {
            claims.Add(new Claim("organizerId", organizerId.Value.ToString()));
        }

        if (teamRole is { } role)
            claims.Add(new Claim(TeamRequirement.RoleClaim, role.ToString()));

        if (!string.IsNullOrWhiteSpace(fullName))
        {
            claims.Add(new Claim("fullName", fullName));
        }

        var token = new JwtSecurityToken(
            issuer: _jwtSettings.Issuer,
            audience: _jwtSettings.Audience,
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(_jwtSettings.ExpirationMinutes),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public (bool IsValid, Guid? UserId, string? Email, string? Role) ValidateToken(string token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return (false, null, null, null);
        }

        var tokenHandler = new JwtSecurityTokenHandler();
        // Disable the default claim type mapping to preserve original JWT claim names
        tokenHandler.InboundClaimTypeMap.Clear();

        var key = Encoding.UTF8.GetBytes(_jwtSettings.SecretKey);

        try
        {
            var validationParameters = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(key),
                ValidateIssuer = true,
                ValidIssuer = _jwtSettings.Issuer,
                ValidateAudience = true,
                ValidAudience = _jwtSettings.Audience,
                ValidateLifetime = true,
                ClockSkew = TimeSpan.Zero
            };

            var principal = tokenHandler.ValidateToken(token, validationParameters, out var validatedToken);

            if (validatedToken is not JwtSecurityToken jwtToken ||
                !jwtToken.Header.Alg.Equals(SecurityAlgorithms.HmacSha256, StringComparison.InvariantCultureIgnoreCase))
            {
                return (false, null, null, null);
            }

            var userIdClaim = principal.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
            var emailClaim = principal.FindFirst(JwtRegisteredClaimNames.Email)?.Value;
            var roleClaim = principal.FindFirst(ClaimTypes.Role)?.Value;

            if (string.IsNullOrEmpty(userIdClaim) || !Guid.TryParse(userIdClaim, out var userId))
            {
                return (false, null, null, null);
            }

            return (true, userId, emailClaim, roleClaim);
        }
        catch
        {
            return (false, null, null, null);
        }
    }
}
