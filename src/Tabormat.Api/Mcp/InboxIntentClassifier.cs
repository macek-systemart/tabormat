using System.Globalization;
using System.Text;

namespace Tabormat.Api.Mcp;

/// <summary>
/// A rough label for what a mail from a parent is about (D-113), for <c>triage_inbox</c>: keywords in the subject and the start of the text, without regard to case
/// and diacritics, Czech and English. For the triage it decides nothing: it sorts a pile of mail so that a person (or a model working for one) looks at the urgent ones first,
/// and a label that is wrong costs a glance. It reads untrusted text, so its result is a fixed set of codes, never a part of the text.
/// </summary>
public static class InboxIntentClassifier
{
    public const string Cancellation = "cancellation";
    public const string Payment = "payment";
    public const string Documents = "documents";
    public const string Health = "health";
    public const string Legal = "legal";
    public const string Question = "question";
    public const string Other = "other";

    private static readonly (string Intent, string[] Stems)[] Rules =
    [
        (Cancellation, ["odhlas", "odhlaš", "zrus", "storn", "odstoup", "nemuze se zucastnit", "nemuzeme prijet", "nemuze prijet", "nemohl prijet", "nemuzu prijet", "cancel", "withdraw"]),
        (Payment, ["platb", "platit", "plateb", "plati", "plat$", "zaplat", "nezaplat", "zaplac", "nezaplac", "faktur", "uhrad", "uhraz", "neuhra", "variabiln", "prevod", "prevedl", "poukaz", "invoice", "payment", "paid",
            "vrace", "vrati", "vratk", "preplat", "doplat", "nedoplat", "refund", "slev", "cena", "ceny", "cene", "cenu", "cenou", "cenik", "kolik stoji", "poplat", "zaloh",
            "ucet", "uctu", "uctem", "ucty", "uctech", "ucte$", "uctenk", "uctov", "vyuct", "iban", "bank", "kc$", "czk$", "eur$", "korun", "castk", "castce$", "penez", "penize", "kauc", "splatn", "dluh", "dluz"]),
        (Documents, ["posudek", "potvrzen", "dokument", "priloh", "formular", "prohlaseni", "souhlas", "scan", "podepsan", "attach", "certificate"]),
        (Health, ["alerg", "lekar", "leky", "lekum", "nemoc", "zdravot", "astma", "diabet", "dieta", "intoleran", "epilep", "uraz", "medic", "allerg", "asthma", "pojist", "ockov", "vsi ", "covid", "lek$", "leku", "lekem"]),
        (Legal, ["smlouv", "pravni", "pravnik", "advokat", "soud", "zalob", "gdpr", "osobni udaj", "reklamac", "stiznost", "odskodn", "podm", "contract", "lawyer", "legal", "lawsuit", "complaint"]),
        (Question, ["dotaz", "prosim o", "chtel bych vedet", "chtela bych vedet", "zajima me", "question"]),
    ];

    /// <summary>The codes that apply to the subject and the text (a text of any length; only the first <c>2000</c> characters are read), or <see cref="Other"/> when none does.</summary>
    public static IReadOnlyList<string> Classify(string? subject, string? text)
    {
        var haystack = Normalize(subject + " " + (text is { Length: > 2000 } ? text[..2000] : text));
        var intents = new List<string>();
        foreach (var (intent, stems) in Rules)
        {
            if (stems.Any(stem => ContainsAtWordStart(haystack, Normalize(stem))))
            {
                intents.Add(intent);
            }
        }

        if (!intents.Contains(Question) && haystack.Contains('?'))
        {
            intents.Add(Question);
        }

        return intents.Count == 0 ? [Other] : intents;
    }

    /// <summary>
    /// Whether the stem begins a word of the text: "lekar" is in "lekare" but not in "mlekarna", so a few letters standing inside another word are no match. A stem that ends with <c>$</c> must
    /// also end the word: "lek$" is the word "lek" and not "lekce", "kc$" is "Kč" and not "kcal".
    /// </summary>
    private static bool ContainsAtWordStart(string haystack, string stem)
    {
        var wholeWord = stem.EndsWith('$');
        var needle = wholeWord ? stem[..^1] : stem;
        for (var index = haystack.IndexOf(needle, StringComparison.Ordinal); index >= 0; index = haystack.IndexOf(needle, index + 1, StringComparison.Ordinal))
        {
            var end = index + needle.Length;
            if ((index == 0 || !char.IsLetter(haystack[index - 1])) && (!wholeWord || end == haystack.Length || !char.IsLetter(haystack[end])))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Lower case without diacritics: "Zrušení přihlášky" and "zruseni prihlasky" are the same text.</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(char.ToLowerInvariant(c));
            }
        }

        return builder.ToString();
    }
}
