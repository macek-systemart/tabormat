using System.Globalization;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Services;

/// <summary>Words and checks of the consent page of the AI connection (<c>/pripojeni-ai</c>, D-108, D-118): what is shown about the request, kept out of the markup so it can be tested.</summary>
public static class AiConsent
{
    /// <summary>
    /// What the user must take away (D-108): a connection nobody started here is a connection somebody else wants. It is shown for a verified application
    /// too: whether a vendor ties the answer to the browser that started the connection is not known, so a link somebody else sent could connect the data of
    /// this user to the account of the sender.
    /// </summary>
    public const string PhishingWarning =
        "Schvalte jen připojení, které jste právě sami začali v aplikaci Claude, ChatGPT nebo jiné. "
        + "Pokud vám odkaz na tuto stránku někdo poslal, připojení zamítněte: k vašim údajům by se mohl dostat on, i když je aplikace ověřená.";

    /// <summary>
    /// What the AI does not get whatever the user approves (D-108), unless the organizer gave the AI applications access to every value: the list of the consent page and of
    /// the tab of the AI assistant, one text so the two cannot disagree.
    /// </summary>
    public static IReadOnlyList<string> NeverSeen { get; } =
    [
        "rodná čísla (aplikace dostane jen datum narození)",
        "zdravotní údaje (jen ano nebo ne, jestli dítě má zdravotní omezení) a zdravotní pojišťovnu",
        "obsah nahraných souborů, příloh pošty a dokumentů (jen název, typ a velikost)",
        "vlastní pole formulářů, která pořadatel označil jako citlivá",
        "hesla k účtům",
    ];

    /// <summary>
    /// Under <see cref="NeverSeen"/>: how long the list holds. The organizer may give the access later and it then holds for the connected applications too, so whoever
    /// approves the connection must know that the list is not a promise for ever.
    /// </summary>
    public const string NeverSeenUntilText =
        "Platí to, dokud pořadatel nepovolí AI přístup ke všem údajům. Pak je uvidí i aplikace, které už jsou připojené. Hesla k účtům neuvidí ani potom.";

    /// <summary>What is said instead when the organizer gave the AI applications access to every value (<c>AiReadsAllData</c> of the instance).</summary>
    public const string AllDataText =
        "Pořadatel povolil AI přístup ke všem údajům. Připojená aplikace si přečte všechno, co v Tabormatu vidíte vy, tedy i:";

    /// <summary>The sensitive values an application reads with the access to every value.</summary>
    public static IReadOnlyList<string> SeenWithAllData { get; } =
    [
        "rodná čísla, zdravotní omezení a zdravotní pojišťovnu",
        "adresy, poznámky rodičů a důvod dřívějšího vyzvednutí",
        "odpovědi na otázky, které pořadatel označil jako citlivé",
        "obsah nahraných souborů, příloh pošty a dokumentů",
    ];

    public const string NeverSeenWithAllDataText = "Hesla k účtům neuvidí nikdy.";

    /// <summary>How many characters of the name of the application a sentence of the page carries before it is cut (the whole name is in the row „Aplikace“).</summary>
    public const int NameInSentenceLength = 40;

    /// <summary>
    /// The name as a sentence carries it (D-118, D-119): the first <see cref="NameInSentenceLength"/> characters as the user sees them (text elements, so a letter with
    /// its accents or an emoji is never cut in two) and „…“; a name that is no longer is returned as it is. A name of a hundred letters is the same as a
    /// sentence of a hundred letters otherwise, and a long name is a way to push the rest of the sentence (the warning) out of sight.
    /// </summary>
    public static string ShortName(string? name, int max = NameInSentenceLength)
    {
        if (string.IsNullOrEmpty(name))
        {
            return string.Empty;
        }

        var starts = StringInfo.ParseCombiningCharacters(name);
        return starts.Length <= max ? name : name[..starts[max]].TrimEnd() + "…";
    }

    /// <summary>The role of the user as the sentence „připojujete účet … jako …“ says it.</summary>
    public static string RoleName(UserRole role) => role switch
    {
        UserRole.Organizer => "pořadatel",
        UserRole.Parent => "rodič",
        UserRole.Admin => "administrátor",
        _ => role.ToString(),
    };

    /// <summary>The address the code is sent to is on this machine (a desktop client such as Claude Code), not on a server somewhere.</summary>
    public static bool IsLoopbackHost(string? host) => host is "127.0.0.1" or "localhost" or "::1" or "[::1]";

    /// <summary>
    /// Where the code of a consent goes, for the list of connected applications (D-119): „tento počítač“ for an address on this machine, the host for anything else;
    /// several addresses are listed once each.
    /// </summary>
    public static string ReturnText(IEnumerable<string> hosts)
    {
        var places = hosts.Select(host => IsLoopbackHost(host) ? "tento počítač" : host).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return places.Count == 0 ? "neznámá adresa" : string.Join(", ", places);
    }

    /// <summary>
    /// Who the connected application is, for the list (D-119): a verified one by the host of its metadata document, an unverified one with such a document by
    /// that host, one that registered itself as what it is. The same facts the consent page showed before the user approved.
    /// </summary>
    public static string OriginText(bool verifiedVendor, string? clientIdHost) => (verifiedVendor, clientIdHost) switch
    {
        (true, { } host) => $"Ověřená aplikace z adresy {host}.",
        (_, { } host) => $"Údaje o aplikaci jsou z adresy {host}, Tabormat ji neověřil.",
        _ => "Aplikace se zaregistrovala sama, Tabormat o ní nemá ověřené údaje.",
    };

    /// <summary>
    /// The host has a label in punycode (<c>xn--</c>): the API accepts a client address only in ASCII, so a name with letters of another alphabet arrives in this form
    /// (<c>xn--clude-5ve.ai</c> is the <c>claude.ai</c> of a Cyrillic a). Shown as it is, with a word about what it may mean (D-118).
    /// </summary>
    public static bool HasInternationalLabel(string? host) =>
        host is not null && host.Split('.').Any(label => label.StartsWith("xn--", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The address the API answered with is one the browser may be sent to: https, or http on this machine (a desktop client), and on the host the page told the
    /// user the code would go to (<paramref name="requestHost"/>, the one of the request) or on this machine. Anything else (a script, a file, a scheme or a host the
    /// API never produced for this request) is not followed: the answer came from our own API, so this is a belt over the braces, and the host check keeps the
    /// page from sending the user somewhere other than where the page said. Both hosts are compared in the one form the API writes them in (the ASCII form of
    /// the host, lower case, an address of version 6 without its brackets).
    /// </summary>
    public static bool IsNavigable(string? redirectUrl, string? requestHost)
    {
        if (!Uri.TryCreate(redirectUrl, UriKind.Absolute, out var uri)
            || !(uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
        {
            return false;
        }

        var host = BareHost(uri.IdnHost);
        return IsLoopbackHost(host) || (host.Length > 0 && host == BareHost(requestHost));
    }

    private static string BareHost(string? host) => (host ?? string.Empty).Trim().Trim('[', ']').ToLowerInvariant();

    /// <summary>„do 14:35 (ještě asi 9 minut)“, from the expiry of the request, in Prague time; „právě vypršela“ when it is behind us.</summary>
    public static string ValidityText(DateTime expiresAtUtc, DateTimeOffset now)
    {
        var left = DateTime.SpecifyKind(expiresAtUtc, DateTimeKind.Utc) - now.UtcDateTime;
        if (left <= TimeSpan.Zero)
        {
            return "Žádost právě vypršela.";
        }

        var minutes = Math.Max(1, (int)Math.Ceiling(left.TotalMinutes));
        return $"Žádost platí do {PragueTime.ToPrague(expiresAtUtc):HH:mm} (ještě {CzechPlural.Format(minutes, "minuta", "minuty", "minut")}).";
    }
}
