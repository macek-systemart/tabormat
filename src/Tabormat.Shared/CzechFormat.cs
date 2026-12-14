using System.Globalization;

namespace Tabormat.Shared;

/// <summary>
/// Numbers and amounts in text the user reads (server messages, e-mails, the UI), always in cs-CZ whatever the culture
/// of the process: a container without a locale would format 4500 as „4500.00“. One place for the server and the
/// frontend (<c>Tabormat.Frontend.Services.Money</c> delegates here).
/// </summary>
public static class CzechFormat
{
    private static readonly CultureInfo Czech = CultureInfo.GetCultureInfo("cs-CZ");

    // The number and its symbol never break apart; the cs-CZ thousands separator is already a no-break space.
    private const char Nbsp = ' ';

    /// <summary>A plain number without trailing zeros: 200.00 → „200“, 2.5 → „2,5“, 1234.5 → „1 234,5“.</summary>
    public static string Number(decimal value) => value.ToString("#,0.##", Czech);

    /// <summary>An amount with haléře and no currency: „4 500,00“ (e-mail templates append „Kč“ themselves).</summary>
    public static string Amount(decimal amount) => amount.ToString("N2", Czech);

    /// <summary>An amount with haléře and the currency symbol: „4 500,00 Kč“.</summary>
    public static string Money(decimal amount, string? currency = "CZK") => $"{Amount(amount)}{Nbsp}{CurrencySymbol(currency)}";

    /// <summary>
    /// A price or an overview amount with the currency symbol: whole crowns without decimals („4 500 Kč“), an amount with
    /// haléře keeps them („1 490,50 Kč“). The UI (<c>Money.Format</c>) and the poster read it the same way.
    /// </summary>
    public static string Price(decimal amount, string? currency = "CZK") =>
        $"{amount.ToString(amount == decimal.Truncate(amount) ? "N0" : "N2", Czech)}{Nbsp}{CurrencySymbol(currency)}";

    /// <summary>
    /// The term of an event: „24.01.2027 – 31.01.2027“, or one date for a one-day event („14.01.2027“, D-051) — the UI,
    /// the poster and the print application read it the same way.
    /// </summary>
    public static string Term(DateTime start, DateTime end) =>
        start.Date == end.Date
            ? start.ToString("dd.MM.yyyy", Czech)
            : $"{start.ToString("dd.MM.yyyy", Czech)} – {end.ToString("dd.MM.yyyy", Czech)}";

    /// <summary>„Kč“ for CZK (and a missing currency); any other currency keeps its upper-case ISO code.</summary>
    public static string CurrencySymbol(string? currency) =>
        string.IsNullOrWhiteSpace(currency) || string.Equals(currency.Trim(), "CZK", StringComparison.OrdinalIgnoreCase)
            || string.Equals(currency.Trim(), "Kč", StringComparison.OrdinalIgnoreCase)
            ? "Kč"
            : currency.Trim().ToUpperInvariant();
}
