using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.IdentityModel.Tokens;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>Signed JWT with the claims the API issues (sub, email, role, optional organizerId, teamRole and fullName).</summary>
public static class TestJwt
{
    private static readonly SymmetricSecurityKey Key = new("TestSecretKeyForUnitTestingPurposes1234567890"u8.ToArray());

    public static string Create(string email, Guid userId, string role, Guid? organizerId = null, string? fullName = null, string? teamRole = null)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new(JwtRegisteredClaimNames.Email, email),
            new(ClaimTypes.Role, role),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };

        if (organizerId.HasValue)
        {
            claims.Add(new Claim("organizerId", organizerId.Value.ToString()));
        }

        if (teamRole is not null)
        {
            claims.Add(new Claim("teamRole", teamRole));
        }

        if (!string.IsNullOrWhiteSpace(fullName))
        {
            claims.Add(new Claim("fullName", fullName));
        }

        var token = new JwtSecurityToken(
            issuer: "test-issuer",
            audience: "test-audience",
            claims: claims,
            expires: DateTime.UtcNow.AddHours(1),
            signingCredentials: new SigningCredentials(Key, SecurityAlgorithms.HmacSha256));

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
