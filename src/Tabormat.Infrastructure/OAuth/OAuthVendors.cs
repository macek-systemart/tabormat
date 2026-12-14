using System.Text;
using Tabormat.Application.Security;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.OAuth;

/// <summary>
/// Which clients are the clients of a vendor Tabormat knows (D-112). Anybody can register a client under any name, so the name proves nothing; what the
/// consent page can say is where the client's own document is. A client is verified when it is known by a metadata document at a host of
/// <c>Mcp:VerifiedClientHosts</c>: the host is the one of the <c>client_id</c> and is compared as a whole (<c>claude.ai</c> is not <c>evil.claude.ai.example</c>
/// and not <c>claude.ai.</c>), and the vendor controls what is served from its host. A client that registered itself is never verified.
/// </summary>
public static class OAuthVendors
{
    private static readonly (string Name, OAuthVendor Vendor)[] VendorNames =
    [
        ("claude", OAuthVendor.Claude), ("anthropic", OAuthVendor.Claude),
        ("chatgpt", OAuthVendor.ChatGpt), ("openai", OAuthVendor.ChatGpt),
        ("tabormat", OAuthVendor.Tabormat),
    ];

    /// <summary>The host of the <c>client_id</c> of a client known by a metadata document; null for any other client.</summary>
    public static string? ClientIdHost(OAuthClient client) => ClientIdHost(client.Source, client.ClientId);

    public static string? ClientIdHost(OAuthClientSource source, string clientId) =>
        source == OAuthClientSource.Cimd && Uri.TryCreate(clientId, UriKind.Absolute, out var uri) ? uri.Host : null;

    public static bool IsVerified(OAuthClient client, IEnumerable<string> verifiedHosts) => IsVerified(client.Source, client.ClientId, verifiedHosts);

    public static bool IsVerified(OAuthClientSource source, string clientId, IEnumerable<string> verifiedHosts) =>
        ClientIdHost(source, clientId) is { } host && verifiedHosts.Contains(host, StringComparer.Ordinal);

    /// <summary>
    /// Letters of other alphabets that are drawn like a Latin one, each with the Latin letter it imitates: Cyrillic and Greek mostly (<c>Clаude</c> with a Cyrillic
    /// <c>а</c> is the name of a vendor to a human and a different word to a string comparison), then the lookalikes of the Armenian, Lisu and Cherokee scripts
    /// and the small capitals of Latin. Keyed by the character as written, not by its lower case, because some lookalikes are only alike in one case (Greek
    /// <c>Η</c> is an <c>H</c>, Greek <c>η</c> is not an <c>h</c>). The lookup is made <b>before</b> the compatibility decomposition, which would turn some of
    /// them into another letter (the Greek lunate sigma <c>ϲ</c> U+03F2 becomes the final sigma, which is no <c>c</c>). Latin letters with a mark (<c>é</c>) and the
    /// wide and mathematical forms of Latin letters are not here: the decomposition in <see cref="VendorsNamed"/> reduces them. Not reduced by it, and so
    /// dropped like any other letter that is not here: the Latin letters with a bar (<c>ł ø đ ħ</c>) and the ASCII lookalikes (<c>0</c> for <c>o</c>,
    /// <c>rn</c> for <c>m</c>): the warning helps the user read the name, it is no gate.
    /// </summary>
    private static readonly Dictionary<char, char> Lookalikes = new()
    {
        // Cyrillic, lower case (only the letters that are alike in lower case: а is an a, but н is not an h).
        ['\u0430'] = 'a', ['\u0435'] = 'e', ['\u0455'] = 's', ['\u0456'] = 'i', ['\u0458'] = 'j', ['\u043E'] = 'o', ['\u0440'] = 'p', ['\u0441'] = 'c', ['\u0443'] = 'y', ['\u0445'] = 'x', ['\u04BB'] = 'h', ['\u0501'] = 'd',
        ['\u051B'] = 'q', ['\u051D'] = 'w', ['\u04CF'] = 'l',
        // Cyrillic, upper case (the capital I of the Byelorussian-Ukrainian alphabet, U+0406, is in AmbiguousI).
        ['\u0410'] = 'a', ['\u0412'] = 'b', ['\u0415'] = 'e', ['\u0405'] = 's', ['\u0408'] = 'j', ['\u041A'] = 'k', ['\u041C'] = 'm', ['\u041D'] = 'h', ['\u041E'] = 'o', ['\u0420'] = 'p', ['\u0421'] = 'c',
        ['\u0422'] = 't', ['\u0423'] = 'y', ['\u0425'] = 'x', ['\u0500'] = 'd', ['\u051A'] = 'q', ['\u051C'] = 'w', ['\u04C0'] = 'l', ['\u04BA'] = 'h',
        // Greek, lower case (the lunate sigma, U+03F2, is a c).
        ['\u03B1'] = 'a', ['\u03B5'] = 'e', ['\u03B9'] = 'i', ['\u03BA'] = 'k', ['\u03BD'] = 'v', ['\u03BF'] = 'o', ['\u03C1'] = 'p', ['\u03C4'] = 't', ['\u03C5'] = 'u', ['\u03C7'] = 'x', ['\u03F2'] = 'c',
        // Greek, upper case (the capital iota, U+0399, is in AmbiguousI; the capital lunate sigma, U+03F9, is a C).
        ['\u0391'] = 'a', ['\u0392'] = 'b', ['\u0395'] = 'e', ['\u0396'] = 'z', ['\u0397'] = 'h', ['\u039A'] = 'k', ['\u039C'] = 'm', ['\u039D'] = 'n', ['\u039F'] = 'o', ['\u03A1'] = 'p', ['\u03A4'] = 't',
        ['\u03A5'] = 'y', ['\u03A7'] = 'x', ['\u03F9'] = 'c',
        // Armenian: seh, vo, ho and oh.
        ['\u057D'] = 'u', ['\u0578'] = 'n', ['\u0570'] = 'h', ['\u0585'] = 'o',
        // Lisu: ca, la, a, u, da, e.
        ['\uA4DA'] = 'c', ['\uA4E1'] = 'l', ['\uA4EE'] = 'a', ['\uA4F4'] = 'u', ['\uA4D3'] = 'd', ['\uA4F0'] = 'e',
        // Cherokee: tli, tle, go, a, gv.
        ['\u13DF'] = 'c', ['\u13DE'] = 'l', ['\u13AA'] = 'a', ['\u13A0'] = 'd', ['\u13AC'] = 'e',
        // Latin small capitals: C, L, A, U, D, E.
        ['\u1D04'] = 'c', ['\u029F'] = 'l', ['\u1D00'] = 'a', ['\u1D1C'] = 'u', ['\u1D05'] = 'd', ['\u1D07'] = 'e',
        // Latin letters that are no ASCII letters: the script g (U+0261), the alpha (U+0251), the dotless i.
        ['\u0261'] = 'g', ['\u0251'] = 'a', ['\u0131'] = 'i',
    };

    /// <summary>
    /// The capital letters that are drawn like both an <c>i</c> and an <c>l</c> in a sans-serif face: the Greek iota and the Byelorussian-Ukrainian I. The name is
    /// read both ways (every one of them as <c>i</c>, then every one as <c>l</c>): <c>ΙaudΕ</c> is Claude with an l, <c>OpenAΙ</c> is OpenAI with an i. Two readings
    /// of all of them at once are enough because no name of a vendor holds both an <c>i</c> and an <c>l</c> (a test says so); a name that mixed the two readings
    /// would need two such letters in it.
    /// </summary>
    private static readonly HashSet<char> AmbiguousI = ['\u0399', '\u0406'];

    /// <summary>
    /// The vendors whose name the name has in it, ignoring case, spaces and punctuation (<c>Claude (official)</c>, <c>Chat-GPT</c>), accents and the lookalikes of
    /// other alphabets (<see cref="Lookalikes"/>); empty for a name that has none. What is compared is only what survives the folding: ASCII letters and digits
    /// and the lookalikes. Every other letter is dropped, so a letter that draws as nothing (the Hangul fillers <c>U+3164</c>, <c>U+FFA0</c>, <c>U+115F</c>) put
    /// into the middle of a name does not hide it.
    /// </summary>
    public static IReadOnlyList<OAuthVendor> VendorsNamed(string name)
    {
        var readings = Readings(name);
        var named = new List<OAuthVendor>();
        foreach (var (vendorName, vendor) in VendorNames)
        {
            if (!named.Contains(vendor) && readings.Any(reading => reading.Contains(vendorName, StringComparison.Ordinal)))
            {
                named.Add(vendor);
            }
        }

        return named;
    }

    /// <summary>The shortest name of the organization, folded, that the name of a client is compared with: a shorter one is in too many names to be a sign.</summary>
    public const int MinInstanceNameLength = 4;

    /// <summary>
    /// The name has in it the name or the short name of the organization of the instance, folded like the names of the vendors (<see cref="VendorsNamed"/>): the
    /// connector of the instance bears that name in the AI application (the page AI asistent), so a client that calls itself after the organization is warned of like
    /// one that calls itself Tabormat, which has no callback to vouch for it either. A name of the organization of fewer than <see cref="MinInstanceNameLength"/>
    /// letters and digits once folded is no sign and is not compared.
    /// </summary>
    public static bool NamesInstance(string name, IEnumerable<string?> instanceNames)
    {
        var readings = Readings(name);
        return instanceNames
            .Where(instanceName => !string.IsNullOrWhiteSpace(instanceName))
            .SelectMany(instanceName => Readings(instanceName!))
            .Where(folded => folded.Length >= MinInstanceNameLength)
            .Any(folded => readings.Any(reading => reading.Contains(folded, StringComparison.Ordinal)));
    }

    /// <summary>The name as it is compared: the folded letters and digits, read once with every ambiguous capital as an <c>i</c> and once as an <c>l</c>.</summary>
    private static string[] Readings(string name)
    {
        var asI = new StringBuilder(name.Length);
        var asL = new StringBuilder(name.Length);
        // A rune at a time: a lone surrogate is read as the replacement character (and dropped), so a text that is not valid Unicode cannot throw, and the
        // lookalikes are looked up before the decomposition changes them.
        foreach (var rune in name.EnumerateRunes())
        {
            if (rune.IsBmp && TryFold((char)rune.Value, asI, asL))
            {
                continue;
            }

            // Compatibility decomposition: wide and mathematical letters become the plain ones, and a letter with a mark becomes the letter and a mark (which is
            // dropped below like every other character that is neither an ASCII letter or digit nor a lookalike).
            foreach (var c in rune.ToString().Normalize(NormalizationForm.FormKD))
            {
                TryFold(c, asI, asL);
            }
        }

        return [asI.ToString(), asL.ToString()];
    }

    /// <summary>Appends what the character stands for in both readings; false when it is a character that is not compared at all (and nothing was appended).</summary>
    private static bool TryFold(char c, StringBuilder asI, StringBuilder asL)
    {
        if (Lookalikes.TryGetValue(c, out var latin))
        {
            asI.Append(latin);
            asL.Append(latin);
            return true;
        }

        if (AmbiguousI.Contains(c))
        {
            asI.Append('i');
            asL.Append('l');
            return true;
        }

        if (c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9'))
        {
            asI.Append(char.ToLowerInvariant(c));
            asL.Append(char.ToLowerInvariant(c));
            return true;
        }

        return false;
    }

    /// <summary>The name has the name of a vendor in it (<see cref="VendorsNamed"/>). Said of an unverified client it is a warning sign; a verified one is allowed to have it.</summary>
    public static bool NameClaimsVendor(string name) => VendorsNamed(name).Count > 0;

    /// <summary>
    /// The vendors the name claims that the callback of the request does not vouch for (<see cref="OAuthRedirectUriPolicy.VendorOfCallback"/> of the allowlist of this
    /// instance): a name of Claude with a code that goes to the callback of Claude is vouched for, the same name with the callback of ChatGPT (or with a loopback
    /// address, or with an address the operator configured) is not. A name that claims two vendors needs both to be vouched for, which one callback cannot do.
    /// </summary>
    public static IReadOnlyList<OAuthVendor> UnvouchedVendors(string name, string redirectUri, OAuthRedirectUriPolicy redirects)
    {
        var vouched = redirects.VendorOfCallback(redirectUri);
        return [.. VendorsNamed(name).Where(vendor => vendor != vouched)];
    }

    /// <summary>The name of a vendor as the consent page says it.</summary>
    public static string DisplayName(OAuthVendor vendor) => vendor switch
    {
        OAuthVendor.Claude => "Claude",
        OAuthVendor.ChatGpt => "ChatGPT",
        _ => "Tabormat",
    };
}
