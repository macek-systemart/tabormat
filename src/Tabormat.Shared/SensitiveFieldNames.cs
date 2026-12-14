using System.Text;

namespace Tabormat.Shared;

/// <summary>
/// Whether the name of a custom field of an event talks about health (D-108, D-113, D-114). The editor of the fields uses it to preset the box "Citlivý údaj" of a new
/// field. The server never guesses on its own afterwards: the flag is what the organizer saved.
/// Both the name and the stems are compared without diacritics and case, and a stem has to begin a word of the name ("lek" is in "lek na astma" but not in "kolektiv",
/// "zdrav" is in "zdravotní stav" but not in "pozdrav"). A stem that ends with a space is a whole word ("lek " is the word "lék", not "lekce").
/// </summary>
public static class SensitiveFieldNames
{
    /// <summary>The stems as they are compared: lower case, no diacritics; a trailing space means a whole word.</summary>
    public static IReadOnlyList<string> Stems { get; } =
    [
        "alerg", "zdrav", "lekar", "leky", "lekum", "lek ", "lecb", "medik", "diagn", "diet", "astm", "ockov", "nemoc", "epilep", "diabet", "cukrovk", "intoleran",
        "pojist", "rodne cislo", "postiz", "handicap",
    ];

    /// <summary>The name in the form the stems are looked for in: folded, every run of characters other than letters and digits as one space, a space at both ends.</summary>
    public static string Normalize(string? label)
    {
        var folded = SearchText.Fold(label);
        var builder = new StringBuilder(folded.Length + 2).Append(' ');
        var gap = true;
        foreach (var character in folded)
        {
            if (char.IsAsciiLetterOrDigit(character))
            {
                builder.Append(character);
                gap = false;
            }
            else if (!gap)
            {
                builder.Append(' ');
                gap = true;
            }
        }

        if (!gap)
        {
            builder.Append(' ');
        }

        return builder.ToString();
    }

    public static bool LooksSensitive(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return false;
        }

        var name = Normalize(label);
        foreach (var stem in Stems)
        {
            if (name.Contains(' ' + stem, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
