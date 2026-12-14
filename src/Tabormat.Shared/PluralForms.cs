using System.Globalization;

namespace Tabormat.Shared;

/// <summary>
/// Czech plural forms for counts in text the user reads, for the server and the frontend alike (the frontend's
/// <c>CzechPlural</c> delegates here): 1 → <c>one</c> („1 rok“), 2–4 → <c>few</c> („3 roky“), 0 and 5+ → <c>many</c>
/// („5 let“, „21 let“ – Czech, unlike Russian, has no 21 = 1 rule). Audit P8: „3 let“, „alespoň 2 znaků“ and
/// „maximálně 2 možností“ came from interpolating the count next to a fixed noun.
/// </summary>
public static class PluralForms
{
    private static readonly CultureInfo Czech = CultureInfo.GetCultureInfo("cs-CZ");

    /// <summary>The noun form that agrees with <paramref name="count"/>.</summary>
    public static string Select(long count, string one, string few, string many) => Math.Abs(count) switch
    {
        1 => one,
        >= 2 and <= 4 => few,
        _ => many
    };

    /// <summary>The count with the agreeing noun form, e.g. „1 přihláška“, „3 přihlášky“, „1 234 přihlášek“.</summary>
    public static string Format(long count, string one, string few, string many) =>
        $"{count.ToString("N0", Czech)} {Select(count, one, few, many)}";

    /// <summary>„1 rok“, „3 roky“, „5 let“.</summary>
    public static string Years(long count) => Format(count, "rok", "roky", "let");

    /// <summary>„1 měsíc“, „3 měsíce“, „12 měsíců“.</summary>
    public static string Months(long count) => Format(count, "měsíc", "měsíce", "měsíců");

    /// <summary>„1 znak“, „3 znaky“, „5 znaků“; the limit stays a plain number („2000 znaků“) like the fixed ones in the messages.</summary>
    public static string Characters(long count) => $"{count} {Select(count, "znak", "znaky", "znaků")}";

    /// <summary>
    /// The age limits of an event: „3–4 roky“ (the noun agrees with the upper limit), „od 3 let“, „do 1 roku“; empty
    /// without a limit. <paramref name="between"/> is what stands between the limits („–“, „ – “, „ až “).
    /// </summary>
    public static string AgeRange(int? minAge, int? maxAge, string between = "–")
    {
        if (minAge.HasValue && maxAge.HasValue)
        {
            return $"{minAge}{between}{maxAge} {Select(maxAge.Value, "rok", "roky", "let")}";
        }

        // After "od" / "do" the noun is in the genitive: 1 → „roku“, otherwise „let“ („od 2 let“, „do 15 let“)
        if (minAge.HasValue)
        {
            return $"od {minAge} {Select(minAge.Value, "roku", "let", "let")}";
        }

        if (maxAge.HasValue)
        {
            return $"do {maxAge} {Select(maxAge.Value, "roku", "let", "let")}";
        }

        return string.Empty;
    }
}
