namespace Tabormat.Shared;

/// <summary>
/// Why a sign-in with Google ended without a session: the callback sends the browser to the sign-in page (or to "Heslo a účet" for a linking) with one of these
/// codes in the fragment (<c>#google-error=…</c>), and the page says the sentence. Only the code travels, so a page can never be made to show a text of somebody else.
/// </summary>
public static class GoogleSignInErrors
{
    public const string Cancelled = "cancelled";
    public const string OrganizerAccount = "organizer-account";
    public const string LinkRequired = "link-required";
    public const string EmailNotVerified = "email-not-verified";
    public const string NotSetUp = "not-set-up";
    public const string Disabled = "disabled";
    public const string Expired = "expired";
    public const string Failed = "failed";
    public const string OtherGoogleAccount = "other-google";
    public const string LinkedElsewhere = "linked-elsewhere";

    public const string OrganizerAccountText = "Účet pořadatele se přes Google nepřihlašuje. Přihlaste se e-mailem a heslem.";

    public const string LinkRequiredText = "Účet s tímto e-mailem už existuje. Přihlaste se heslem a Google si propojte v Heslo a účet.";

    public const string FailedText = "Přihlášení přes Google se nepodařilo. Zkuste to prosím znovu.";

    private static readonly Dictionary<string, string> Texts = new(StringComparer.Ordinal)
    {
        [Cancelled] = "Přihlášení přes Google jste zrušili. Můžete to zkusit znovu, nebo se přihlásit e-mailem a heslem.",
        [OrganizerAccount] = OrganizerAccountText,
        [LinkRequired] = LinkRequiredText,
        [EmailNotVerified] = "Google tento e-mail neověřil. Použijte jiný účet Google, nebo se zaregistrujte e-mailem a heslem.",
        [NotSetUp] = "Aplikace ještě není nastavená. Registrace se otevře, až majitel dokončí první nastavení.",
        [Disabled] = "Přihlášení přes Google je vypnuté. Přihlaste se e-mailem a heslem.",
        [Expired] = "Přihlášení přes Google vypršelo. Zkuste to prosím znovu.",
        [Failed] = FailedText,
        [OtherGoogleAccount] = "Účet s tímto e-mailem je propojený s jiným účtem Google. Přihlaste se tím, nebo e-mailem a heslem.",
        [LinkedElsewhere] = "Tento účet Google už patří jinému účtu v aplikaci. Odpojte ho tam, nebo použijte jiný.",
    };

    /// <summary>The sentence of a code; an unknown code (a hand-made address) gets the general one.</summary>
    public static string TextOf(string? code) => code is not null && Texts.TryGetValue(code, out var text) ? text : FailedText;

    /// <summary>The code is one of the known ones.</summary>
    public static bool IsKnown(string? code) => code is not null && Texts.ContainsKey(code);
}
