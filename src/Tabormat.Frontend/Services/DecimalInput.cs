using System.Globalization;

namespace Tabormat.Frontend.Services;

/// <summary>
/// Decimal numbers of <c>&lt;input type="number"&gt;</c>. The browser hands over (and accepts) the value in the
/// invariant format with a dot – "4500.50" – whatever the language of the page. The app runs with the cs-CZ culture, so
/// the culture-dependent <c>decimal.TryParse</c> dropped such a value (price 4500.50 vanished, a lower limit 50.5 was
/// saved as none) and <c>ToString()</c> would write "50,5", which a number input shows as empty.
/// </summary>
public static class DecimalInput
{
    /// <summary>The value as the browser sends it: sign and one decimal point, no thousands separator, no exponent.</summary>
    public static bool TryParse(string? value, out decimal result) =>
        decimal.TryParse(value?.Trim(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out result);

    public static decimal? ParseOrNull(string? value) => TryParse(value, out var result) ? result : null;

    /// <summary>
    /// The value for the <c>value</c> attribute of a number input: "4500", "4500.5", "50.5" (no trailing zeros, nothing
    /// rounded); null when empty.
    /// </summary>
    public static string? Format(decimal? value) => value?.ToString("0.############################", CultureInfo.InvariantCulture);
}
