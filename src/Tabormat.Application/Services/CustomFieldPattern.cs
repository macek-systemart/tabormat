using System.Text.RegularExpressions;

namespace Tabormat.Application.Services;

/// <summary>
/// Validační vzor vlastního pole zadává pořadatel a server ho spouští nad vstupem rodiče — vždy s timeoutem, jinak
/// katastrofický backtracking (ReDoS) zablokuje vlákno API.
/// </summary>
public static class CustomFieldPattern
{
    public const int MaxLength = 500;

    public static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(100);

    /// <returns>Česká chybová hláška pro pořadatele, nebo <c>null</c>, když je vzor použitelný.</returns>
    public static string? Validate(string? pattern)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            return null;
        }

        if (pattern.Length > MaxLength)
        {
            return $"Validační vzor může mít nejvýše {MaxLength} znaků.";
        }

        try
        {
            _ = new Regex(pattern, RegexOptions.None, MatchTimeout);
            return null;
        }
        catch (ArgumentException)
        {
            return "Validační vzor není platný regulární výraz.";
        }
    }
}
