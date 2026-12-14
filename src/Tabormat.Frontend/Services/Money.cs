using System.Globalization;
using Tabormat.Shared;

namespace Tabormat.Frontend.Services;

/// <summary>
/// Amounts shown to users, always in cs-CZ with the currency symbol „Kč“ (never the ISO code „CZK“).
/// <see cref="Format"/> is for prices and overviews (whole crowns without decimals), <see cref="FormatExact"/> for
/// invoices and payments (always with haléře).
/// </summary>
public static class Money
{
    private static readonly CultureInfo Czech = CultureInfo.GetCultureInfo("cs-CZ");

    /// <summary>
    /// Price or overview amount: „4 500 Kč“; an amount with haléře keeps them („1 490,50 Kč“). The number and its symbol
    /// never break apart (<see cref="CzechFormat.Price"/>, shared with the poster).
    /// </summary>
    public static string Format(decimal amount, string? currency = "CZK") => CzechFormat.Price(amount, currency);

    /// <summary>The price of an event for parents: <see cref="Format"/>, or „Zdarma“ for a free event (D-052).</summary>
    public static string FormatPrice(decimal price, string? currency = "CZK") =>
        FreeEvent.IsFree(price) ? "Zdarma" : Format(price, currency);

    /// <summary>The number part of <see cref="Format"/> („4 500“), for layouts that style the symbol separately.</summary>
    public static string FormatNumber(decimal amount) =>
        amount.ToString(amount == decimal.Truncate(amount) ? "N0" : "N2", Czech);

    /// <summary>Invoice or payment amount with haléře: „4 500,00 Kč“ (one formatter with the server's messages and e-mails).</summary>
    public static string FormatExact(decimal amount, string? currency = "CZK") => CzechFormat.Money(amount, currency);

    /// <summary>„Kč“ for CZK (and a missing currency); any other currency keeps its upper-case ISO code.</summary>
    public static string Symbol(string? currency) => CzechFormat.CurrencySymbol(currency);
}
