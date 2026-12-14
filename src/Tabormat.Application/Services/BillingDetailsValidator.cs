using System.Text.RegularExpressions;

namespace Tabormat.Application.Services;

/// <summary>
/// Tax identification of an organizer as printed on invoices to parents: a VAT payer must have a DIČ (otherwise the
/// invoice is not a valid tax document, § 29 ZDPH), and Czech IČO/DIČ must have the right shape.
/// The IČO/DIČ format is checked only for a new or changed value, so an organizer with legacy data can still edit
/// other billing fields.
/// </summary>
public static partial class BillingDetailsValidator
{
    public const string VatPayerWithoutDic = "Plátce DPH musí mít ve fakturačních údajích vyplněné DIČ.";
    public const string InvalidIco = "IČO musí mít přesně 8 číslic.";
    public const string InvalidDic = "DIČ musí mít tvar CZ a 8 až 10 číslic (např. CZ12345678).";

    /// <summary>Trims the value; an empty value becomes null.</summary>
    public static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Normalized DIČ: trimmed and upper-case (cz12345678 → CZ12345678).</summary>
    public static string? NormalizeDic(string? value) => Normalize(value)?.ToUpperInvariant();

    /// <summary>Returns a Czech error message, or null when the billing details are valid.</summary>
    public static string? Validate(string? ico, string? dic, string? country, bool isVatPayer,
        string? currentIco = null, string? currentDic = null)
    {
        ico = Normalize(ico);
        dic = NormalizeDic(dic);

        if (isVatPayer && dic is null)
        {
            return VatPayerWithoutDic;
        }

        var isCzech = string.IsNullOrWhiteSpace(country) || string.Equals(country.Trim(), "CZ", StringComparison.OrdinalIgnoreCase);
        if (!isCzech)
        {
            return null;
        }

        if (ico is not null && ico != Normalize(currentIco) && !CzechIco().IsMatch(ico))
        {
            return InvalidIco;
        }

        if (dic is not null && dic != NormalizeDic(currentDic) && !CzechDic().IsMatch(dic))
        {
            return InvalidDic;
        }

        return null;
    }

    [GeneratedRegex(@"^\d{8}$", RegexOptions.CultureInvariant)]
    private static partial Regex CzechIco();

    [GeneratedRegex(@"^CZ\d{8,10}$", RegexOptions.CultureInvariant)]
    private static partial Regex CzechDic();
}
