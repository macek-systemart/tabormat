using System.Text.RegularExpressions;

namespace Tabormat.Shared;

/// <summary>The brand color of an organizer: a hex color <c>#RRGGBB</c>, stored upper-case. A blank value means no color.</summary>
public static partial class BrandColor
{
    public const string Pattern = "^#[0-9A-Fa-f]{6}$";

    public const string InvalidMessage = "Barva musí mít tvar #RRGGBB, například #1A7F4B.";

    /// <summary>Whether <paramref name="value"/> (trimmed) is a hex color of six digits with the leading #.</summary>
    public static bool IsValid(string? value) => value is not null && HexColor().IsMatch(value.Trim());

    /// <summary>The upper-case form of a valid color; null for a blank value; throws for anything else (check <see cref="IsValid"/> first).</summary>
    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return IsValid(value) ? value.Trim().ToUpperInvariant() : throw new ArgumentException(InvalidMessage, nameof(value));
    }

    [GeneratedRegex(Pattern, RegexOptions.CultureInvariant)]
    private static partial Regex HexColor();
}
