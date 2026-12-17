using System.Text.RegularExpressions;

namespace Tabormat.Application.Services.InboundMail;

/// <summary>The subject of an e-mail for the comparison of conversations that are shown as related. It decides nothing about where a message belongs.</summary>
public static partial class MailSubject
{
    // "Re:", "RE[2]:", "Fwd:", "FW:", "Odp:", "Předáno:" and their repetitions; the count in brackets is what some older clients write.
    [GeneratedRegex(@"^(\s*(re|fwd?|odp|odpověď|předáno|aw|wg)\s*(\[\d{1,3}\])?\s*:)+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Prefixes();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhiteSpace();

    /// <summary>The subject without the prefixes of answers and forwards, on one line and in lower case; empty when nothing is left.</summary>
    public static string Comparable(string? subject) =>
        WhiteSpace().Replace(Prefixes().Replace(subject ?? string.Empty, string.Empty), " ").Trim().ToLowerInvariant();
}
