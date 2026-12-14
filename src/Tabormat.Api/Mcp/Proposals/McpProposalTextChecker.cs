using Tabormat.Application.Services;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.Mcp.Proposals;

/// <summary>
/// The guard of the texts of a proposal (D-123): what the user is told before "Použít", never a reason to hide the proposal. A text is judged as the recipient would read it (an HTML field after
/// <see cref="EmailHtml.Sanitize"/>), by the same functions as the draft of a reply (<see cref="McpOutboundTextGuard"/>): a character nobody sees, a birth number, a bank account that is not the
/// organizer's, an address that is neither the organizer's nor the platform's, a signed link of the platform. The marks and the formatting that the text <b>already holds today</b> are the
/// organizer's own and are not warned of again (the count of every hidden character, of every unusual declaration of a style and of every direction must not grow, D-123, B-414 N6).
/// </summary>
public sealed class McpProposalTextChecker
{
    public const string HiddenCharacter = "hidden_character";
    public const string BirthNumber = "birth_number";
    public const string ForeignAccount = "foreign_account";
    public const string ForeignLink = "foreign_link";
    public const string SignedLink = "signed_link";
    public const string Styling = "styling";

    private static readonly Dictionary<string, string> Messages = new(StringComparer.Ordinal)
    {
        [HiddenCharacter] = "Text obsahuje znak, který čtenář nevidí (například značku směru čtení nebo nulové mezery). Takový znak může změnit, co se zobrazí.",
        [BirthNumber] = "Text obsahuje něco, co vypadá jako rodné číslo. Rodné číslo se do návrhu nepatří.",
        [ForeignAccount] = "Text uvádí číslo bankovního účtu, které není vaše. Zkontrolujte, komu platba půjde.",
        [ForeignLink] = "Text odkazuje na adresu nebo e-mail, které nejsou vaše ani Tabormatu. Zkontrolujte, kam čtenář přijde.",
        [SignedLink] = "Text obsahuje podepsaný odkaz Tabormatu na dokument. Takový odkaz do textu nepatří.",
        [Styling] = "Text má neobvyklé formátování (skrytý nebo zmenšený text, směr čtení), které editor sám nevytváří. Zkontrolujte náhled.",
    };

    public static string MessageOf(string code) => Messages[code];

    /// <summary>
    /// The warnings of one field, the proposed value judged against <paramref name="stored"/> (the value of the target today, which the proposal replaces; null where there is none).
    /// <paramref name="allowance"/> is what the text may name; <paramref name="apiHosts"/> the hosts of the API of the platform.
    /// </summary>
    public IReadOnlyList<McpProposalWarning> Check(string field, string? proposed, string? stored, bool isHtml, McpTextAllowance allowance, IReadOnlySet<string> apiHosts)
    {
        if (string.IsNullOrWhiteSpace(proposed))
        {
            return [];
        }

        var read = isHtml ? EmailHtml.Sanitize(proposed) : proposed;
        var before = isHtml ? EmailHtml.Sanitize(stored) : stored ?? string.Empty;
        var codes = new HashSet<string>(StringComparer.Ordinal);

        foreach (var problem in McpOutboundTextGuard.ProblemsOf(read, allowance))
        {
            switch (problem)
            {
                case McpTextProblem.BirthNumber: codes.Add(BirthNumber); break;
                case McpTextProblem.ForeignAccount: codes.Add(ForeignAccount); break;
            }
        }

        // The hidden characters the text holds today stay: only a count that grew is the proposal's.
        var hiddenBefore = McpOutboundTextGuard.HiddenRuneCountsOf(before);
        if (McpOutboundTextGuard.HiddenRuneCountsOf(read).Any(rune => rune.Value > hiddenBefore.GetValueOrDefault(rune.Key)))
        {
            codes.Add(HiddenCharacter);
        }

        if (McpOutboundTextGuard.ContainsSignedLink(read))
        {
            codes.Add(SignedLink);
        }

        if (McpOutboundTextGuard.HasForeignAddress(read, allowance, apiHosts))
        {
            codes.Add(ForeignLink);
        }

        if (isHtml)
        {
            // The attributes read as the sanitizer parsed them, each value decoded once: the address behind a quote that an entity hid is the one the browser goes to (N1).
            if (McpProposalHtmlReader.UnclearAddressesOf(read).Any()
                || McpProposalHtmlReader.AddressesOf(read).Any(uri => !IsAllowed(uri, allowance, apiHosts)))
            {
                codes.Add(ForeignLink);
            }

            if (Exceeds(McpProposalHtmlReader.UnusualStylesOf(read), McpProposalHtmlReader.UnusualStylesOf(before)))
            {
                codes.Add(Styling);
            }
        }

        return [.. codes.Order(StringComparer.Ordinal).Select(code => new McpProposalWarning { Code = code, Message = Messages[code], Field = field })];
    }

    // An address the organizer or the platform owns: an allowed host, an exact address of the allowance (the logo), or the signed link of the platform on the host of the API (warned of on its own).
    private static bool IsAllowed(Uri uri, McpTextAllowance allowance, IReadOnlySet<string> apiHosts)
    {
        var host = McpOutboundTextGuard.HostOfAddress(uri.AbsoluteUri);
        if (host is null)
        {
            return false;
        }

        return allowance.Hosts.Contains(host)
            || (McpOutboundTextGuard.LinkKeyOf(uri.AbsoluteUri) is { } key && allowance.Links.Contains(key))
            || (apiHosts.Contains(host) && uri.AbsolutePath.Contains("/mcp/links", StringComparison.Ordinal));
    }

    /// <summary>The proposed list has an entry more often than the stored one does.</summary>
    private static bool Exceeds(IReadOnlyList<string> proposed, IReadOnlyList<string> stored)
    {
        var counts = stored.GroupBy(s => s, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        return proposed.GroupBy(s => s, StringComparer.Ordinal).Any(g => g.Count() > counts.GetValueOrDefault(g.Key));
    }
}
