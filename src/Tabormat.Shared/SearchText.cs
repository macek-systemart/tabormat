using System.Globalization;
using System.Text;

namespace Tabormat.Shared;

/// <summary>
/// Porovnání hledaného textu: velikost písmen, diakritika a okrajové mezery nehrají roli („sumava “ najde „Šumava“,
/// „novak“ najde „Novák“). Frontend ji používá pro filtry nad načteným seznamem, databáze pro stejné hledání dělá
/// PostgreSQL <c>unaccent</c> (<c>SearchDbFunctions.Unaccent</c>, jehož tělo v .NET je <see cref="RemoveDiacritics"/>).
/// </summary>
public static class SearchText
{
    /// <summary>Text oříznutý, bez diakritiky a malými písmeny; null je prázdný text.</summary>
    public static string Fold(string? value) => RemoveDiacritics(value?.Trim()).ToLowerInvariant();

    /// <summary>Text bez diakritiky (kombinující znaménka po rozkladu FormD); velikost písmen zůstává.</summary>
    public static string RemoveDiacritics(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        string decomposed;
        try
        {
            decomposed = value.Normalize(NormalizationForm.FormD);
        }
        catch (Exception ex) when (ex is PlatformNotSupportedException or ArgumentException)
        {
            // A runtime without normalization data (invariant globalization): the search still ignores case and spaces,
            // it just does not fold diacritics, instead of failing the page.
            return value;
        }

        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(character);
            }
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>Obsahuje <paramref name="value"/> hledaný text? Prázdné hledání se shoduje se vším, null hodnota s ničím.</summary>
    public static bool Contains(string? value, string? search) =>
        value is not null && Fold(value).Contains(Fold(search), StringComparison.Ordinal);
}
