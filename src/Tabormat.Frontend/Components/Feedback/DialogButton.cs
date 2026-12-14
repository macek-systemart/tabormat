namespace Tabormat.Frontend.Components.Feedback;

/// <summary>
/// The footer buttons of the invoice and bulk dialogs (B-184): one height (44 px, the touch target of Modal's footer),
/// one weight and one padding for the way out, the confirmation and a destructive confirmation. The dialogs came from
/// two former copies (D-061) with two looks side by side.
/// </summary>
public static class DialogButton
{
    private const string Base =
        "inline-flex items-center justify-center gap-2 h-11 px-5 rounded-lg text-sm font-semibold whitespace-nowrap transition-colors disabled:opacity-50 disabled:cursor-not-allowed";

    /// <summary>Zrušit / Zavřít.</summary>
    public const string Secondary = Base + " border border-border text-text-primary hover:bg-bg-input";

    /// <summary>The dialog's confirmation (Uložit, Vygenerovat, Odeslat …).</summary>
    public const string Primary = Base + " bg-primary text-on-primary hover:brightness-90";

    /// <summary>A destructive confirmation (Stornovat, Vrátit platbu).</summary>
    public const string Danger = Base + " bg-red-600 text-white hover:bg-red-700";
}
