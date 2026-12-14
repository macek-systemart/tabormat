using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Tabormat.Application.Services;

/// <summary>
/// The 6-digit e-mail verification code (D-059): generation, the form a user may type it in, and the stored hash. The
/// hash includes the account id (six digits alone repeat across accounts) and the registration it was issued for (the
/// account's security stamp, which every registration of a pending account replaces), so a code of an earlier
/// registration never verifies a later one. It is compared in constant time.
/// </summary>
public static class VerificationCodes
{
    public const int Length = 6;

    /// <summary>A uniformly random code with leading zeros ("004217").</summary>
    public static string Generate() =>
        RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", CultureInfo.InvariantCulture);

    /// <summary>
    /// The code as typed or pasted ("123 456", "123-456", surrounding spaces), or null when it is not six digits after
    /// removing spaces and dashes.
    /// </summary>
    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return null;
        }

        var compact = new string(input.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());
        return compact.Length == Length && compact.All(char.IsAsciiDigit) ? compact : null;
    }

    /// <param name="registrationStamp">The account's <c>SecurityStamp</c> when the code is issued (one per registration).</param>
    public static string Hash(Guid userId, Guid registrationStamp, string code) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes($"{userId:N}:{registrationStamp:N}:{code}")));

    public static bool Matches(string storedHash, Guid userId, Guid registrationStamp, string code) =>
        CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(storedHash),
            Encoding.ASCII.GetBytes(Hash(userId, registrationStamp, code)));
}
