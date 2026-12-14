using System.Numerics;
using System.Text.RegularExpressions;

namespace Tabormat.Shared;

/// <summary>
/// Calculates Czech IBAN from a Czech bank account number in format [prefix-]accountNumber/bankCode.
/// Uses the ISO 7064 Mod 97-10 algorithm.
/// </summary>
public static partial class CzechIbanCalculator
{
    // Pattern: optional prefix (1-6 digits) with dash, then account number (2-10 digits), slash, bank code (4 digits)
    [GeneratedRegex(@"^(?:(\d{1,6})-)?(\d{2,10})/(\d{4})$")]
    private static partial Regex CzechAccountRegex();

    /// <summary>
    /// Tries to compute a Czech IBAN from a Czech bank account number.
    /// </summary>
    /// <param name="czechAccountNumber">Account in format [prefix-]accountNumber/bankCode, e.g. "19-123457/0710" or "123456789/0100"</param>
    /// <param name="iban">The computed IBAN if successful, null otherwise.</param>
    /// <returns>True if the account number was valid and IBAN was computed.</returns>
    public static bool TryComputeIban(string? czechAccountNumber, out string? iban)
    {
        iban = null;

        if (string.IsNullOrWhiteSpace(czechAccountNumber))
            return false;

        var match = CzechAccountRegex().Match(czechAccountNumber.Trim());
        if (!match.Success)
            return false;

        var prefix = match.Groups[1].Success ? match.Groups[1].Value : "0";
        var accountNumber = match.Groups[2].Value;
        var bankCode = match.Groups[3].Value;

        // Build BBAN: bankCode (4) + prefix (6, zero-padded) + accountNumber (10, zero-padded)
        var bban = $"{bankCode}{prefix.PadLeft(6, '0')}{accountNumber.PadLeft(10, '0')}";

        // Calculate check digits: BBAN + "CZ00" → numeric (C=12, Z=35) → mod 97
        // Numeric string: bban + "1235" + "00"
        var numericString = bban + "123500";
        var remainder = BigInteger.Parse(numericString) % 97;
        var checkDigits = (int)(98 - remainder);

        iban = $"CZ{checkDigits:D2}{bban}";
        return true;
    }
}
