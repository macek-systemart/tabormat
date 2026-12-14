using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Tabormat.Application.Services;
using Tabormat.Shared;

namespace Tabormat.Api.Mcp;

/// <summary>What <see cref="McpOutboundTextGuard"/> found in a text that the person at the keyboard has to deal with.</summary>
public enum McpTextProblem
{
    None,

    /// <summary>A birth number (R6): only the application takes it.</summary>
    BirthNumber,

    /// <summary>A bank account or an IBAN that is not the organizer's (R3).</summary>
    ForeignAccount,

    /// <summary>A link, a web address or an e-mail address of a site or a person the organizer or the platform does not own (R3).</summary>
    ForeignLink,

    /// <summary>A character the reader does not see (a direction mark, a zero-width character, a variation selector, a control character), which a text of an assistant may not hold (third correction round).</summary>
    HiddenCharacter,
}

/// <summary>
/// What an AI may not put into a text on its own (D-120, R3 and R6), in one place. A text of a write tool reaches parents (an e-mail, a question, the name of a document,
/// the signature) and a model is steered by what it reads, so the three things that move money or conversations stay with the person at the keyboard: the number of a
/// bank account, a link or an address of another site, and a birth number. The rules are one pure function (<see cref="Check"/>), the call filter (<see cref="McpInputGuard"/>)
/// applies it to every text argument of every write tool, and a test walks the bypasses. It is a second layer, not the protection: no tool writes a text that parents or the public read, since such a
/// text goes to them only after a step of a person in the app (D-120, fourth correction round); the guard judges what the tools still take as a text (a note, a search, the own data of a parent, a code)
/// and the text of a draft that a person reads.
/// <para>
/// <b>What is checked is what the reader sees.</b> The text is folded first (<see cref="Fold"/>): the entities of HTML are decoded (named, numeric, with or without the
/// semicolon), the form is NFKC (fullwidth digits, letters and punctuation become ASCII), digits of other scripts become 0 to 9, invisible and ignorable characters
/// (the Unicode category Cf, the variation selectors, the Hangul fillers, the control characters) are removed, the look-alikes of the slash, the hyphen and the full stop are
/// the ASCII ones, and <b>every run of white space (a line break, a no-break or a narrow space included) becomes one space</b>, so that "987654321  /  0100" is "987654321 / 0100".
/// Then three views are judged and a finding in any of them counts: the folded text itself (with its tags, so that what a tag hides in a text-mode mail is still seen), the text
/// rendered without tags, comments and declarations (<c>&lt;b&gt;123&lt;/b&gt;456/0800</c> is <c>123456/0800</c>), and the text the way the mail sanitizer
/// (<see cref="EmailHtml.Sanitize"/>) leaves it, which is what a stored or sent HTML text really shows: it drops <c>&lt;style&gt;</c>, <c>&lt;script&gt;</c>, <c>&lt;template&gt;</c>
/// and the like <i>with what is inside them</i>, so <c>98765&lt;style&gt;x&lt;/style&gt;4321/0100</c> is the account <c>987654321/0100</c> there.
/// </para>
/// <para>
/// <b>Order</b>: accounts that are allowed (the organizer's own) are set aside first, so a bank account that looks like a birth number
/// (<c>NNNNNN/NNNN</c> with a valid date) is not refused as one; then birth numbers (<see cref="McpText.ContainsBirthNumber"/>); then every other account and IBAN; then links:
/// the host of every address (the part after the scheme, the userinfo refused, the port dropped, the IDN as punycode, without <c>www.</c>), every <c>href</c>, <c>src</c> and the
/// like (the schemes <c>javascript:</c> and <c>data:</c> refused, a relative address that begins with a slash or a backslash refused because a browser reads <c>/\evil.example</c>
/// as a host, a variable of the template only when it is one that holds a URL of Tabormat), every <c>mailto:</c> and every bare e-mail address.
/// </para>
/// <para>
/// <b>Addresses without a scheme.</b> A word with dots in it is judged by what stands behind its last dot (<see cref="McpTopLevelDomains"/>): <c>www.</c> in front of it, a path behind it
/// (<c>label.tld/x</c>, any two to 63 letters as the top-level domain, so <c>bit.ly/3xYzAb</c> and a domain newer than the list are caught), or a top-level domain of the root zone make
/// it a link, <b>in any case</b>: a domain does not tell capitals from lower case and a mail client shows and links <c>evil.Top</c> as it does <c>evil.top</c>, so there is no exception for a word
/// that begins a sentence. The price is a false alarm on a sentence that lacks the space after its full stop (<c>den.Na</c>, <c>webu.Info</c>, <c>Děkujeme.Pro</c>, <c>včas.Auto</c>): the message says
/// to put the space in. Whatever precedes the word (a colon, dots, a slash) does not hide it (<c>Platba:evil.example/x</c>, <c>Viz...evil.example/platba</c>).
/// </para>
/// <para>
/// <b>What the reader does not see</b> (third correction round). Everything above judges what the reader sees, and one thing makes the reader see something other than the text: a
/// character that is not seen (the marks and overrides of the direction of the text, the zero-width characters, the variation selectors, the control characters: <see cref="HiddenRunesOf"/>). No filter
/// judges what it hides, so it is an <b>error</b> (<see cref="McpTextProblem.HiddenCharacter"/>). The shape of a token of a signed link is refused wherever it stands, with the white space and the tags
/// taken out. The draft of a reply, which a person reads and edits before anything leaves, is judged only for the birth number. No tool stores HTML any more (D-120, fourth correction round), so a
/// style of a text is not judged, and no text of a tool has a stored version that could allow something: what a tool writes is judged on its own.
/// </para>
/// <para>
/// <b>Links of the platform.</b> A signed document link (<c>/api/mcp/links/</c>, compared after percent-decoding and the removal of dot segments, on any host) is never part of a text of a
/// tool: it opens a document of a family for whoever holds it. The host of the API is no allowed host either: a text may hold the exact addresses of <see cref="McpTextAllowance.Links"/>
/// (the logo of the organizer in the signature) and nothing else of it.
/// </para>
/// <para>
/// <b>Limits</b>, so that nobody expects more: a number said in words, a number split between two sentences, an account without a bank code, a link in an image, a birth number written
/// with a hyphen (<c>060101-1234</c>) are not seen; a school year <c>2026/2027</c> is not an account
/// (four digits), a date <c>1. 7. 2026/2027</c> and a list of numbers that ends so (<c>10, 11, 12/2026</c>) are. An emoji that carries a variation selector or a joiner cannot be written by a tool, and a
/// name with a zero-width non-joiner of a script that needs it is written in the application. The guard refuses and says so; it does not rewrite.
/// </para>
/// </summary>
public static partial class McpOutboundTextGuard
{
    public const string BirthNumberText = "Rodné číslo zadávejte jen v aplikaci Tabormat.";

    public const string ForeignAccountText = "Bankovní údaje lze do textu vložit jen v aplikaci Tabormat.";

    public const string ForeignLinkText = "Nový odkaz na jiný web vložte v aplikaci. Za tečkou na konci věty napište mezeru, jinak se slovo za ní bere za adresu webu.";

    public const string HiddenCharacterText = "Text obsahuje neviditelný znak (třeba skrytý znak za emoji). Napište ho bez něj, nebo ho upravte v aplikaci Tabormat.";

    /// <summary>The variables of a template that hold the URL of a page of Tabormat: the only ones a link may be made of (lower case).</summary>
    private static readonly HashSet<string> UrlVariables = new(StringComparer.Ordinal) { "applicationurl", "invoiceurl", "parentapplicationurl", "resetlink" };

    /// <summary>The variables that hold the e-mail address of the organizer: the only ones <c>mailto:</c> may be made of (lower case).</summary>
    private static readonly HashSet<string> MailVariables = new(StringComparer.Ordinal) { "organizeremail" };

    // The length of an IBAN by the country (ISO 13616): a token that starts with anything else is no IBAN, which keeps a code like VS2026000123456 out of it.
    private static readonly Dictionary<string, int> IbanLengths = "AD24 AE23 AL28 AT20 AZ28 BA20 BE16 BG22 BH22 BR29 BY28 CH21 CR22 CY28 CZ24 DE22 DK18 DO28 EE20 EG29 ES24 FI18 FO18 FR27 GB22 GE22 GI23 GL18 GR27 GT28 HR21 HU28 IE22 IL23 IQ23 IS26 IT27 JO30 KW30 KZ20 LB28 LC32 LI21 LT20 LU20 LV21 MC27 MD24 ME22 MK19 MR27 MT31 MU30 NL18 NO15 PK24 PL28 PS29 PT25 QA29 RO24 RS22 SA24 SC31 SE24 SI19 SK24 SM27 ST25 SV28 TL23 TN24 TR26 UA29 VA22 VG24 XK20"
        .Split(' ').ToDictionary(entry => entry[..2], entry => int.Parse(entry[2..], CultureInfo.InvariantCulture), StringComparer.Ordinal);

    private static readonly HashSet<string> BlockTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "div", "br", "li", "ul", "ol", "tr", "td", "th", "table", "tbody", "thead", "h1", "h2", "h3", "h4", "h5", "h6", "blockquote", "pre", "hr",
    };

    // The names of HTML5 that stand for an ASCII character and can hide a part of a link or a number; WebUtility knows only the HTML 4 ones.
    private static readonly Dictionary<string, string> NamedEntities = new(StringComparer.Ordinal)
    {
        ["Tab"] = "\t", ["NewLine"] = "\n", ["excl"] = "!", ["quot"] = "\"", ["QUOT"] = "\"", ["num"] = "#", ["dollar"] = "$", ["percnt"] = "%", ["amp"] = "&", ["AMP"] = "&",
        ["apos"] = "'", ["lpar"] = "(", ["rpar"] = ")", ["ast"] = "*", ["midast"] = "*", ["plus"] = "+", ["comma"] = ",", ["period"] = ".", ["sol"] = "/", ["colon"] = ":",
        ["semi"] = ";", ["lt"] = "<", ["LT"] = "<", ["equals"] = "=", ["gt"] = ">", ["GT"] = ">", ["quest"] = "?", ["commat"] = "@", ["lsqb"] = "[", ["lbrack"] = "[",
        ["bsol"] = "\\", ["rsqb"] = "]", ["rbrack"] = "]", ["Hat"] = "^", ["lowbar"] = "_", ["UnderBar"] = "_", ["grave"] = "`", ["DiacriticalGrave"] = "`", ["lcub"] = "{",
        ["lbrace"] = "{", ["verbar"] = "|", ["vert"] = "|", ["VerticalLine"] = "|", ["rcub"] = "}", ["rbrace"] = "}", ["nbsp"] = " ", ["hyphen"] = "-", ["dash"] = "-",
    };

    /// <summary>The wording of a problem for the model (the text of the error of the tool).</summary>
    public static string MessageOf(McpTextProblem problem) => problem switch
    {
        McpTextProblem.BirthNumber => BirthNumberText,
        McpTextProblem.ForeignAccount => ForeignAccountText,
        McpTextProblem.ForeignLink => ForeignLinkText,
        McpTextProblem.HiddenCharacter => HiddenCharacterText,
        _ => string.Empty,
    };

    /// <summary>The reason of the audit for a problem (<see cref="McpAuditReasons"/>).</summary>
    public static string ReasonOf(McpTextProblem problem) => problem switch
    {
        McpTextProblem.BirthNumber => McpAuditReasons.BirthNumber,
        McpTextProblem.ForeignAccount => McpAuditReasons.ForeignAccount,
        McpTextProblem.ForeignLink => McpAuditReasons.ForeignLink,
        McpTextProblem.HiddenCharacter => McpAuditReasons.HiddenCharacter,
        _ => string.Empty,
    };

    /// <summary>
    /// The first problem of <paramref name="text"/> against <paramref name="allowance"/>, or <see cref="McpTextProblem.None"/>. With <paramref name="birthNumberOnly"/> only
    /// the birth number is judged (the reply tool, which judges the rest itself and answers it with a draft).
    /// </summary>
    public static McpTextProblem Check(string? text, McpTextAllowance allowance, bool birthNumberOnly = false) => ProblemsOf(text, allowance, birthNumberOnly).FirstOrDefault();

    /// <summary>
    /// The problems of <paramref name="text"/> against <paramref name="allowance"/> in the order <see cref="Check"/> takes them, one at a time (so the first is the answer of <see cref="Check"/> and the
    /// rest is read only by whoever wants it all: the warnings of a draft that a person reads). A character that is not seen comes first, because everything after it
    /// judges what the reader sees and this is what makes the reader see something else; it is judged on the text as it is written and not at all with <paramref name="birthNumberOnly"/> (the
    /// draft of a reply, which a person reads and edits before anything leaves).
    /// </summary>
    public static IEnumerable<McpTextProblem> ProblemsOf(string? text, McpTextAllowance allowance, bool birthNumberOnly = false)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            yield break;
        }

        if (!birthNumberOnly && HiddenRunesOf(text).Count > 0)
        {
            yield return McpTextProblem.HiddenCharacter;
        }

        var views = ViewsOf(text);
        var findings = views.Select(Extract).ToList();

        // 1. the accounts that are allowed are set aside, so that they do not meet the check of the birth number
        foreach (var (view, found) in views.Zip(findings))
        {
            var rest = view;
            foreach (var account in found.AccountSpans.Where(span => allowance.Accounts.Contains(span.Key)).OrderByDescending(span => span.Start))
            {
                rest = string.Concat(rest.AsSpan(0, account.Start), " ", rest.AsSpan(account.Start + account.Length));
            }

            if (McpText.ContainsBirthNumber(rest))
            {
                yield return McpTextProblem.BirthNumber;
                break;
            }
        }

        if (birthNumberOnly)
        {
            yield break;
        }

        // 2. every other account and IBAN
        if (findings.Any(found => found.AccountSpans.Any(span => !allowance.Accounts.Contains(span.Key))))
        {
            yield return McpTextProblem.ForeignAccount;
        }

        // 3. links, web addresses and e-mail addresses: a signed link of the platform never, a host that is allowed or an exact address that is, an e-mail address that is
        if (findings.Any(found => found.Invalid
            || found.SignedLink
            || found.Links.Any(link => !allowance.Hosts.Contains(link.Host) && !allowance.Links.Contains(link.Key))
            || found.Mails.Any(mail => !allowance.Mails.Contains(mail))))
        {
            yield return McpTextProblem.ForeignLink;
        }
    }

    /// <summary>Whether the text names a signed document link of the platform, in any of the views of the reader (a draft that holds one is warned of, a text of a tool that holds one is refused).</summary>
    public static bool ContainsSignedLink(string? text) => !string.IsNullOrWhiteSpace(text) && ViewsOf(text).Any(HasSignedLink);

    /// <summary>
    /// Whether the text holds a link, a web address or an e-mail address that is neither allowed nor a signed document link of the platform (an address under <c>/mcp/links</c> on one of
    /// <paramref name="platformApiHosts"/>), or an address that cannot be read. It is the second signal next to <see cref="ContainsSignedLink"/>: a draft that holds a signed link and a foreign
    /// address has both, one does not hide the other (a signed-looking path on any other host is a foreign address).
    /// </summary>
    public static bool HasForeignAddress(string? text, McpTextAllowance allowance, IReadOnlySet<string> platformApiHosts) =>
        !string.IsNullOrWhiteSpace(text) && ViewsOf(text).Select(Extract).Any(found => found.Invalid
            || found.Links.Any(link => !(platformApiHosts.Contains(link.Host) && link.Path.Contains("/mcp/links", StringComparison.Ordinal))
                && !allowance.Hosts.Contains(link.Host) && !allowance.Links.Contains(link.Key))
            || found.Mails.Any(mail => !allowance.Mails.Contains(mail)));

    /// <summary>
    /// The code points of the characters of <paramref name="text"/> that a reader does not see and a tool may not write: the format characters (the marks and the
    /// overrides of the direction, the zero-width characters, the soft hyphen, the byte order mark, the tag characters), the variation selectors, the control characters other than the tab and the
    /// line breaks, the private use and the unassigned code points. They are found where <see cref="Fold"/> would remove them: after the entities are decoded and the text is normalized,
    /// four rounds at most, so <c>&amp;#8238;</c> and <c>&amp;amp;#8238;</c> are the same U+202E that the text written as it is.
    /// </summary>
    public static IReadOnlySet<int> HiddenRunesOf(string? text) => HiddenRuneCountsOf(text).Keys.ToHashSet();

    /// <summary>
    /// How many times each of the characters <see cref="HiddenRunesOf"/> finds occurs in <paramref name="text"/> (a character written as an entity counts like the character itself). A person who
    /// edits a stored text keeps the marks it already holds (a direction mark an organizer typed into a Hebrew word): the warning of a proposal is about a count that grew (D-123).
    /// </summary>
    public static IReadOnlyDictionary<int, int> HiddenRuneCountsOf(string? text)
    {
        var found = new Dictionary<int, int>();
        var current = text ?? string.Empty;
        for (var round = 0; round < 4 && current.Length > 0; round++)
        {
            var normalized = DecodeEntities(string.Concat(current.EnumerateRunes().Select(rune => rune.ToString()))).Normalize(NormalizationForm.FormKC);
            var kept = new StringBuilder(normalized.Length);
            foreach (var rune in normalized.EnumerateRunes())
            {
                if (IsIgnorable(rune))
                {
                    found[rune.Value] = found.GetValueOrDefault(rune.Value) + 1;
                }
                else
                {
                    kept.Append(rune.ToString());
                }
            }

            var next = kept.ToString();
            if (string.Equals(next, current, StringComparison.Ordinal))
            {
                break;
            }

            current = next;
        }

        return found;
    }

    /// <summary>The canonical keys of the bank accounts and IBANs <paramref name="text"/> holds, written in any of their forms (the allowance of the organizer is made of them).</summary>
    public static IReadOnlySet<string> AccountKeysOf(string? text) =>
        string.IsNullOrWhiteSpace(text) ? new HashSet<string>(StringComparer.Ordinal)
            : ViewsOf(text).SelectMany(view => Extract(view).AccountSpans).Select(span => span.Key).ToHashSet(StringComparer.Ordinal);

    /// <summary>The host key (ASCII, lower case, no <c>www.</c>) of the address of a site (<c>https://www.Příklad.cz/x</c> or <c>priklad.cz</c>), or null when it has none.</summary>
    public static string? HostOfAddress(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return null;
        }

        var value = Fold(address.Trim());
        var scheme = SchemePattern().Match(value);
        var rest = scheme.Success ? value[scheme.Length..].TrimStart('/', '\\') : value.TrimStart('/', '\\');
        var authority = rest.Split('/', '\\', '?', '#')[0];
        return AuthorityKey(authority);
    }

    /// <summary>
    /// The key an exact address is compared by (<see cref="McpTextAllowance.Links"/>): the host key and the normalized path (percent-decoded, backslashes as slashes, dot segments removed, lower
    /// case, no query, no fragment, no trailing slash), or null when the address has no host.
    /// </summary>
    public static string? LinkKeyOf(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return null;
        }

        var value = Fold(address.Trim());
        var scheme = SchemePattern().Match(value);
        var rest = (scheme.Success ? value[scheme.Length..] : value).TrimStart('/', '\\');
        var end = rest.IndexOfAny(['/', '\\', '?', '#']);
        var host = AuthorityKey(end < 0 ? rest : rest[..end]);
        return host is null ? null : host + NormalizePath(end < 0 ? string.Empty : rest[end..]);
    }

    /// <summary>The address in the form the allowances compare (lower case, the domain in ASCII), or null when it is not an address.</summary>
    public static string? NormalizeMail(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return null;
        }

        var value = Fold(address.Trim()).ToLowerInvariant();
        var at = value.LastIndexOf('@');
        if (at <= 0 || at == value.Length - 1)
        {
            return null;
        }

        return AsciiHost(value[(at + 1)..]) is { } domain ? $"{value[..at]}@{domain}" : null;
    }

    /// <summary>The canonical key of a bank account written in any of its forms, or null when the text is not one (a test and the allowance of the organizer use it).</summary>
    public static string? AccountKeyOf(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return ViewsOf(text).SelectMany(view => Extract(view).AccountSpans).Select(span => span.Key).FirstOrDefault();
    }

    // --- folding: what the reader would see -----------------------------------------------------------------------------------------------------------

    /// <summary>The text folded (see the description of the class) until it no longer changes (four rounds at most, which is more than any client decodes).</summary>
    public static string Fold(string text)
    {
        var current = text;
        for (var round = 0; round < 4; round++)
        {
            var next = FoldOnce(current);
            if (string.Equals(next, current, StringComparison.Ordinal))
            {
                break;
            }

            current = next;
        }

        return current;
    }

    private static string FoldOnce(string text)
    {
        // Lone surrogates become U+FFFD here, which also keeps Normalize from throwing on them.
        var runes = string.Concat(text.EnumerateRunes().Select(rune => rune.ToString()));
        var normalized = DecodeEntities(runes).Normalize(NormalizationForm.FormKC);
        var builder = new StringBuilder(normalized.Length);
        foreach (var rune in normalized.EnumerateRunes())
        {
            if (IsIgnorable(rune))
            {
                continue;
            }

            var mapped = Map(rune);

            // A run of white space of any kind is one space: "98765  4321/0100" and "98765\n4321/0100" read as one number.
            if (mapped == " " && builder.Length > 0 && builder[^1] == ' ')
            {
                continue;
            }

            builder.Append(mapped);
        }

        return builder.ToString();
    }

    private static string DecodeEntities(string text)
    {
        if (!text.Contains('&'))
        {
            return text;
        }

        var numeric = NumericEntity().Replace(text, match =>
        {
            var value = match.Groups["hex"].Success
                ? int.Parse(match.Groups["hex"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                : int.Parse(match.Groups["dec"].Value, NumberStyles.None, CultureInfo.InvariantCulture);
            return Rune.IsValid(value) && value != 0 ? char.ConvertFromUtf32(value) : "�";
        });
        var named = NamedEntity().Replace(numeric, match => NamedEntities.TryGetValue(match.Groups["name"].Value, out var replacement) ? replacement : match.Value);
        return WebUtility.HtmlDecode(named);
    }

    private static bool IsIgnorable(Rune rune)
    {
        var value = rune.Value;
        if (value is '\t' or '\n' or '\r')
        {
            return false;
        }

        return Rune.GetUnicodeCategory(rune) is UnicodeCategory.Format or UnicodeCategory.Control or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned
            || value is 0x034F or 0x115F or 0x1160 or 0x17B4 or 0x17B5 or (>= 0x180B and <= 0x180F) or 0x3164 or (>= 0xFE00 and <= 0xFE0F) or 0xFFA0 or (>= 0xE0100 and <= 0xE01EF);
    }

    private static string Map(Rune rune)
    {
        var value = rune.Value;
        var category = Rune.GetUnicodeCategory(rune);
        if (category == UnicodeCategory.DecimalDigitNumber)
        {
            return ((char)('0' + (int)Rune.GetNumericValue(rune))).ToString();
        }

        return value switch
        {
            '\n' or 0x2028 or 0x2029 => " ",
            0x2044 or 0x2215 or 0x29F8 or 0x2571 or 0xFF0F => "/",
            (>= 0x2010 and <= 0x2015) or 0x2212 or 0xFE58 or 0xFE63 or 0x058A or 0x2E3A or 0x2E3B or 0xFF0D => "-",
            0x3002 or 0xFF61 => ".",
            0x2800 => " ",
            _ when Rune.IsWhiteSpace(rune) => " ",
            _ => rune.ToString(),
        };
    }

    /// <summary>The views a text is judged in: folded with its tags, folded and rendered without them, and folded and cleaned the way the mail sanitizer does (see the description of the class).</summary>
    private static IReadOnlyList<string> ViewsOf(string text)
    {
        var layout = Fold(text);
        var views = new List<string> { layout };
        foreach (var view in new[] { Render(layout), Render(EmailHtml.Sanitize(layout)) })
        {
            if (!views.Contains(view, StringComparer.Ordinal))
            {
                views.Add(view);
            }
        }

        return views;
    }

    private static string Render(string layout)
    {
        var current = layout;
        for (var round = 0; round < 4; round++)
        {
            var stripped = Comment().Replace(current, string.Empty);
            stripped = Declaration().Replace(stripped, string.Empty);
            stripped = Tag().Replace(stripped, match => BlockTags.Contains(match.Groups["name"].Value) ? " " : string.Empty);
            var next = Fold(stripped);
            if (string.Equals(next, current, StringComparison.Ordinal))
            {
                break;
            }

            current = next;
        }

        return current;
    }

    // --- what a view holds ------------------------------------------------------------------------------------------------------------------------------

    private readonly record struct AccountSpan(int Start, int Length, string Key);

    /// <summary>An address a view names: the host key and the normalized path behind it (empty when there is none).</summary>
    private readonly record struct LinkTarget(string Host, string Path)
    {
        public string Key => Host + Path;
    }

    private sealed record Findings(List<AccountSpan> AccountSpans, List<LinkTarget> Links, HashSet<string> Mails, bool Invalid, bool SignedLink);

    private static Findings Extract(string view)
    {
        var found = new Findings([], [], new HashSet<string>(StringComparer.Ordinal), false, HasSignedLink(view));
        FindAccounts(view, found);
        var invalid = false;

        // What is judged here is not judged again as a word with dots in it (the host of an address, the domain of an e-mail address).
        var judged = new List<(int Start, int Length)>();

        // addresses with a scheme
        foreach (Match match in UrlWithScheme().Matches(view))
        {
            var path = PathAt(view, match.Index + match.Length);
            invalid |= !AddHost(match.Groups["auth"].Value, path, found, requireDot: match.Groups["slashes"].Length < 2);
            judged.Add((match.Index, match.Length + path.Length));
        }

        foreach (Match match in MailAddress().Matches(view))
        {
            if (NormalizeMail(match.Groups["m"].Value) is { } mail)
            {
                found.Mails.Add(mail);
            }
            else
            {
                invalid = true;
            }

            judged.Add((match.Index, match.Length));
        }

        // addresses without a scheme: every word with dots in it, wherever it stands (after a colon, after dots, after a slash)
        var rest = Blank(view, judged);
        foreach (Match match in DottedWord().Matches(rest))
        {
            var word = match.Value.TrimEnd('.', '-');
            var path = word.Length == match.Length ? PathAt(rest, match.Index + match.Length) : string.Empty;
            if (BareAddressOf(word, path.Length > 0) is { } address)
            {
                invalid |= !AddHost(address, path, found, requireDot: false);
            }
        }

        // what a tag says: href, src and the like, wherever in the view they stand (a ">" inside a quoted value does not end the tag for a browser, so the tag is not searched for)
        foreach (Match attribute in LinkAttribute().Matches(view))
        {
            invalid |= !AddLinkValue(attribute.Groups["v"].Value, found);
        }

        return found with { Invalid = invalid };
    }

    /// <summary>The view with the given spans replaced by spaces.</summary>
    private static string Blank(string view, List<(int Start, int Length)> spans)
    {
        if (spans.Count == 0)
        {
            return view;
        }

        var blanked = view.ToCharArray();
        foreach (var (start, length) in spans)
        {
            Array.Fill(blanked, ' ', start, Math.Min(length, blanked.Length - start));
        }

        return new string(blanked);
    }

    /// <summary>The path that begins at <paramref name="index"/> (a slash or a backslash and what a browser would take for the rest of the address up to the query), or nothing.</summary>
    private static string PathAt(string text, int index)
    {
        var match = index < text.Length ? PathPattern().Match(text, index) : Match.Empty;
        return match.Success ? match.Value : string.Empty;
    }

    /// <summary>
    /// The address a word with dots stands for (its host), or null when the word is none. The address is the end of the word that has no empty label (the full stops of "Viz...evil.example" are
    /// not part of it). It is an address when it begins with <c>www.</c>, when a path follows it and its last label has the shape of a top-level domain (two to 63 letters), or, without a path,
    /// when its last label is a top-level domain of the root zone, whatever its case.
    /// </summary>
    private static string? BareAddressOf(string word, bool hasPath)
    {
        var labels = new List<string>();
        foreach (var label in word.Split('.').Reverse())
        {
            if (label.Length == 0)
            {
                break;
            }

            labels.Insert(0, label);
        }

        if (labels.Count < 2)
        {
            return null;
        }

        var host = string.Join('.', labels);
        if (WwwLabel().IsMatch(labels[0]))
        {
            return host;
        }

        var last = labels[^1];
        if (!(last.Length is >= 2 and <= 63 && (last.All(char.IsLetter) || last.StartsWith("xn--", StringComparison.OrdinalIgnoreCase))))
        {
            return null;
        }

        if (hasPath)
        {
            return host;
        }

        // No exception for a last label that begins with a capital: "evil.Top" is a link to a mail client as much as "evil.top" (fail closed, D-120).
        return AsciiHost(last) is { } ascii && McpTopLevelDomains.Contains(ascii) ? host : null;
    }

    private static void FindAccounts(string view, Findings found)
    {
        foreach (Match match in AccountNumber().Matches(view))
        {
            var number = DigitsOf(match.Groups["num"].Value);
            if (number.Length < 5)
            {
                continue;
            }

            var prefix = DigitsOf(match.Groups["pre"].Value).TrimStart('0');
            var key = (prefix.Length == 0 ? string.Empty : prefix + "-") + number.TrimStart('0') + "/" + DigitsOf(match.Groups["bank"].Value);
            found.AccountSpans.Add(new AccountSpan(match.Index, match.Length, key));
        }

        foreach (Match match in IbanLike().Matches(view))
        {
            var canonical = new string(match.Groups["iban"].Value.Where(char.IsAsciiLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
            if (IbanLengths.TryGetValue(canonical[..2], out var length) && canonical.Length >= length && IsIban(canonical[..length]))
            {
                found.AccountSpans.Add(new AccountSpan(match.Index, match.Length, canonical[..length]));
            }
        }
    }

    private static bool IsIban(string iban)
    {
        // ISO 7064 mod 97-10: the first four characters go to the end, letters are 10 to 35.
        var remainder = 0;
        foreach (var ch in iban[4..] + iban[..4])
        {
            var value = char.IsAsciiDigit(ch) ? ch - '0' : ch - 'A' + 10;
            remainder = (value < 10 ? remainder * 10 + value : remainder * 100 + value) % 97;
        }

        return remainder == 1;
    }

    private static string DigitsOf(string text) => new(text.Where(char.IsAsciiDigit).ToArray());

    /// <summary>
    /// Adds the address of an authority (everything between the scheme and the first slash) and its <paramref name="path"/>; false when the authority cannot be an ordinary host of a site.
    /// </summary>
    private static bool AddHost(string authority, string path, Findings found, bool requireDot)
    {
        var backslash = authority.IndexOf('\\');
        if (backslash >= 0)
        {
            // A browser ends the authority at a backslash and a parser of RFC 3986 does not: with an @ behind it the two disagree about where the link goes, so it is refused.
            if (authority.Contains('@'))
            {
                return false;
            }

            authority = authority[..backslash];
        }

        if (requireDot && !authority.Contains('.') && !authority.Contains('@') && !authority.Contains('['))
        {
            return true;
        }

        if (AuthorityKey(authority) is { } key)
        {
            found.Links.Add(new LinkTarget(key, NormalizePath(path)));
            return true;
        }

        return false;
    }

    /// <summary>The key of the host of an authority, or null when it has a userinfo, is an IPv6 literal, has a port that is not a number or does not make an ASCII host.</summary>
    private static string? AuthorityKey(string authority)
    {
        if (authority.Contains('@') || authority.StartsWith('['))
        {
            return null;
        }

        var host = authority;
        var colon = host.LastIndexOf(':');
        if (colon >= 0)
        {
            if (!host[(colon + 1)..].All(char.IsAsciiDigit))
            {
                return null;
            }

            host = host[..colon];
        }

        return AsciiHost(host) is { } ascii ? (ascii.StartsWith("www.", StringComparison.Ordinal) ? ascii[4..] : ascii) : null;
    }

    private static string? AsciiHost(string host)
    {
        host = host.Trim().TrimEnd('.');
        if (host.Contains('%'))
        {
            host = Uri.UnescapeDataString(host);
        }

        if (host.Length == 0 || host.Contains('{') || host.Contains('}') || host.Any(ch => ch is ' ' or '/' or '\\' or '@' or '?' or '#' or '<' or '>' or '"'))
        {
            return null;
        }

        try
        {
            return new IdnMapping { AllowUnassigned = false, UseStd3AsciiRules = false }.GetAscii(host).ToLowerInvariant();
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    // --- paths ----------------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The path of an address as it is compared: no query and no fragment, percent-decoded (to a fixed point, three rounds at most), backslashes as slashes, the white space a URL parser drops
    /// removed, repeated slashes as one, the dot segments resolved, lower case, and without the slash or the punctuation of a sentence at its end.
    /// </summary>
    private static string NormalizePath(string path)
    {
        var end = path.IndexOfAny(['?', '#']);
        var normalized = Slashes().Replace(RemoveWhitespace(DecodePercent(end < 0 ? path : path[..end])).Replace('\\', '/').ToLowerInvariant(), "/");
        return ResolveDotSegments(normalized).TrimEnd('/', '.', ',', ';', ':', '!', ')');
    }

    private static string DecodePercent(string text)
    {
        var current = text;
        for (var round = 0; round < 3 && current.Contains('%'); round++)
        {
            var next = Uri.UnescapeDataString(current);
            if (string.Equals(next, current, StringComparison.Ordinal))
            {
                break;
            }

            current = next;
        }

        return current;
    }

    private static string ResolveDotSegments(string path)
    {
        var output = new List<string>();
        foreach (var segment in path.Split('/'))
        {
            switch (segment)
            {
                case ".":
                    break;
                case "..":
                    if (output.Count > 1)
                    {
                        output.RemoveAt(output.Count - 1);
                    }

                    break;
                default:
                    output.Add(segment);
                    break;
            }
        }

        return string.Join('/', output);
    }

    /// <summary>
    /// Whether the view names a signed document link of the platform (<c>/mcp/links</c>, the end of <c>/api/mcp/links/{token}</c>): looked for after percent-decoding, with the backslashes as
    /// slashes, the white space a URL parser drops removed, the repeated slashes as one, once as it is written and once with the dot segments resolved, so <c>/api/x/../mcp/./links/</c> and
    /// <c>/api/mcp/%6Cinks/</c> are found; and by the shape of the token alone (<c>tmat</c>, letters, an underscore and twenty characters of the alphabet of the token, with the white space taken out, so
    /// a token split by spaces, line breaks or tags is found), which is a secret of its own wherever it stands. It is judged on every host: the link opens a document of a family for whoever has it.
    /// </summary>
    private static bool HasSignedLink(string view)
    {
        var compact = RemoveWhitespace(DecodePercent(view));
        var normalized = Slashes().Replace(compact.Replace('\\', '/').ToLowerInvariant(), "/");
        return normalized.Contains("/mcp/links", StringComparison.Ordinal) || ResolveDotSegments(normalized).Contains("/mcp/links", StringComparison.Ordinal) || SignedTokenShape().IsMatch(compact);
    }

    /// <summary>The value of a link attribute: false when it is something an ordinary link may not be (see the description of the class).</summary>
    private static bool AddLinkValue(string raw, Findings found)
    {
        // A URL parser drops every tab and line break and the spaces around the value.
        var value = RemoveWhitespace(raw);
        if (value.Length == 0 || value.StartsWith('#'))
        {
            return true;
        }

        if (value.StartsWith("{{", StringComparison.Ordinal))
        {
            var variable = TemplateVariable().Match(value);
            return variable.Success && UrlVariables.Contains(variable.Groups["name"].Value.ToLowerInvariant());
        }

        var scheme = SchemePattern().Match(value);
        if (scheme.Success)
        {
            var name = scheme.Groups["scheme"].Value.ToLowerInvariant();
            switch (name)
            {
                case "http" or "https" or "ftp" or "ftps" or "ws" or "wss":
                    return AddAddress(value[scheme.Length..].TrimStart('/', '\\'), found);
                case "mailto":
                    return AddMailto(value[scheme.Length..], found);
                case "tel" or "sms":
                    return true;
                default:
                    return false;
            }
        }

        if (value.StartsWith("//", StringComparison.Ordinal) || value.StartsWith("\\\\", StringComparison.Ordinal))
        {
            return AddAddress(value.TrimStart('/', '\\'), found);
        }

        // A relative address that begins with a slash or a backslash: a browser reads "/\evil.example" and "\/evil.example" as "//evil.example", and an address without a host has no use in a mail.
        if (value[0] is '/' or '\\')
        {
            return false;
        }

        // A value that begins like an address without a scheme (evil.example/pay): a link, whatever the client makes of it.
        var bare = DottedWord().Match(value);
        if (!bare.Success || bare.Index != 0)
        {
            return true;
        }

        var word = bare.Value.TrimEnd('.', '-');
        var path = word.Length == bare.Length ? PathAt(value, bare.Length) : string.Empty;
        return BareAddressOf(word, path.Length > 0) is not { } address || AddHost(address, path, found, requireDot: false);
    }

    /// <summary>The address that follows the scheme of a link value (authority and path, up to the query), added.</summary>
    private static bool AddAddress(string address, Findings found)
    {
        var end = address.IndexOfAny(['/', '\\', '?', '#']);
        return AddHost(end < 0 ? address : address[..end], end < 0 ? string.Empty : address[end..], found, requireDot: false);
    }

    private static bool AddMailto(string target, Findings found)
    {
        var decoded = Uri.UnescapeDataString(target);
        var list = decoded.Split('?')[0];
        if (list.StartsWith("{{", StringComparison.Ordinal))
        {
            var variable = TemplateVariable().Match(list);
            return variable.Success && MailVariables.Contains(variable.Groups["name"].Value.ToLowerInvariant());
        }

        foreach (var part in list.Split(',', ';'))
        {
            if (part.Length == 0)
            {
                continue;
            }

            if (NormalizeMail(part) is not { } mail)
            {
                return false;
            }

            found.Mails.Add(mail);
        }

        return true;
    }

    private static string RemoveWhitespace(string text) => WhitespaceRun().Replace(text, string.Empty);

    // --- patterns -----------------------------------------------------------------------------------------------------------------------------------------

    [GeneratedRegex(@"&#(?:[xX](?<hex>[0-9a-fA-F]{1,6})|(?<dec>[0-9]{1,7}));?", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex NumericEntity();

    [GeneratedRegex(@"&(?<name>[A-Za-z][A-Za-z0-9]{1,31});", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex NamedEntity();

    [GeneratedRegex(@"<!--[\s\S]{0,100000}?(?:-->|$)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Comment();

    // A declaration, CDATA or a processing instruction ("<!x>", "<!DOCTYPE html>", "<?php ?>"): a browser reads it as a comment and shows nothing of it.
    [GeneratedRegex(@"<[!?][^>]{0,2000}>", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Declaration();

    [GeneratedRegex(@"</?(?<name>[A-Za-z][A-Za-z0-9:\-]{0,63})[^>]{0,2000}>", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Tag();

    [GeneratedRegex(@"(?<![A-Za-z0-9_:\-])(?:href|src|action|formaction|background|poster|cite|data|ping|xlink:href|srcset)\s*=\s*(?:""(?<v>[^""]*)""|'(?<v>[^']*)'|(?<v>[^\s>""']+))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex LinkAttribute();

    [GeneratedRegex(@"^(?<scheme>[A-Za-z][A-Za-z0-9+.\-]{0,19}):", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex SchemePattern();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex WhitespaceRun();

    [GeneratedRegex(@"/{2,}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Slashes();

    [GeneratedRegex(@"^\{\{\s*(?<name>[A-Za-z0-9_]{1,64})\s*\}\}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex TemplateVariable();

    // A bank account: an optional prefix, a number and a bank code of four digits; digits of the number may be separated by single spaces, dots or commas, the digits of the bank code by a single
    // space, a space may stand around the slash and the hyphen (the text is folded, so a run of white space is one space). "2026/2027" is no account (four digits).
    [GeneratedRegex(@"(?<!\d)(?:(?<pre>\d{1,6})\s?-\s?)?(?<num>\d(?:[\d .,]{0,12}\d)?)\s?/\s?(?<bank>\d(?:\s?\d){3})(?!\d)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AccountNumber();

    // Two letters, two digits (a space may stand between them) and a run of letters, digits and single separators, wherever it begins (glued to a word or a label it is an IBAN to a reader, "IBANCZ47..."):
    // the validity (the country, the length, the checksum) is judged by the code.
    [GeneratedRegex(@"(?<iban>[A-Za-z]{2}[ \-.]?\d{2}(?:[ \-.]?[A-Za-z0-9]){11,40})", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex IbanLike();

    // After the scheme: slashes or backslashes (a browser takes "https:evil.example" for a link too), then the authority up to the first character that ends it: an IPv6 literal in its
    // brackets, or anything but the characters that end an address in a sentence (a backslash does not end it here: a browser ends the authority there, a parser of RFC 3986 does not).
    [GeneratedRegex(@"(?:https?|ftps?|wss?)[ ]?:(?<slashes>[/\\]{0,3})(?<auth>\[[^\]\s]{1,60}\](?::\d{1,5})?|[^/?#\s<>""'`()\[\],;!*|^“”‘’«»„‚‹›…]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex UrlWithScheme();

    // The path behind an authority, up to the query: it stops at the characters that end an address in a sentence, so a second address behind a comma is found on its own.
    [GeneratedRegex(@"\G[/\\][^?#\s<>""'`()\[\],;!*|^“”‘’«»„‚‹›…]*", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PathPattern();

    // A word that may be an address: letters, digits, hyphens, underscores and full stops, not in the middle of a longer word and not the domain of an e-mail address. What stands
    // in front of it (a colon, full stops, a slash) is no reason to skip it. Whether it is an address is decided by BareAddressOf.
    [GeneratedRegex(@"(?<![\p{L}\p{N}_\-@])[\p{L}\p{N}_][\p{L}\p{N}_\-.]*", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex DottedWord();

    [GeneratedRegex(@"^www\d?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex WwwLabel();

    // The shape of a token of this server (OAuthTokens: tmat_, tmatr_, tmatc_, tmatl_ and a prefix of a later kind) behind which come at least twenty characters of the alphabet of base64url.
    [GeneratedRegex(@"tmat[a-z]{0,16}_[A-Za-z0-9_\-]{20,}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex SignedTokenShape();

    [GeneratedRegex(@"(?<![\p{L}\p{N}._%+\-])(?<m>[\p{L}\p{N}._%+\-]{1,64}@[\p{L}\p{N}\-]+(?:\.[\p{L}\p{N}\-]+)+)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex MailAddress();
}
