using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Services;

/// <summary>
/// Czech plural forms for counts shown to users: 1 → <c>one</c> („1 chlapec“), 2–4 → <c>few</c> („3 chlapci“),
/// 0 and 5+ → <c>many</c> („5 chlapců“, also „21 chlapců“ – Czech, unlike Russian, has no 21 = 1 rule).
/// The rules live in <see cref="PluralForms"/> (shared with the server messages).
/// </summary>
public static class CzechPlural
{
    /// <summary>The noun form that agrees with <paramref name="count"/>.</summary>
    public static string Select(long count, string one, string few, string many) => PluralForms.Select(count, one, few, many);

    /// <summary>The count with the agreeing noun form, e.g. „1 přihláška“, „3 přihlášky“, „1 234 přihlášek“.</summary>
    public static string Format(long count, string one, string few, string many) => PluralForms.Format(count, one, few, many);

    /// <summary>„1 rok“, „3 roky“, „5 let“.</summary>
    public static string Years(long count) => PluralForms.Years(count);

    /// <summary>„3–4 roky“, „od 3 let“, „do 1 roku“ (see <see cref="PluralForms.AgeRange"/>).</summary>
    public static string AgeRange(int? minAge, int? maxAge, string between = "–") => PluralForms.AgeRange(minAge, maxAge, between);

    /// <summary>
    /// The age limits of an event, or the screen's own text for an event without limits (organizer's detail „—“,
    /// parent's detail „Bez omezení“, wizard „bez omezení“; audit A22).
    /// </summary>
    public static string AgeRangeOr(int? minAge, int? maxAge, string withoutLimits, string between = "–")
    {
        var range = AgeRange(minAge, maxAge, between);
        return range.Length > 0 ? range : withoutLimits;
    }

    /// <summary>Children by gender, e.g. „1 chlapec, 3 dívky, 5 jiných“; genders without children are left out.</summary>
    public static string GenderBreakdown(GenderBreakdownResponse breakdown)
    {
        var parts = new List<string>();
        if (breakdown.MaleCount > 0) parts.Add(Format(breakdown.MaleCount, "chlapec", "chlapci", "chlapců"));
        if (breakdown.FemaleCount > 0) parts.Add(Format(breakdown.FemaleCount, "dívka", "dívky", "dívek"));
        if (breakdown.OtherCount > 0) parts.Add(Format(breakdown.OtherCount, "jiné", "jiné", "jiných"));
        return string.Join(", ", parts);
    }
}
