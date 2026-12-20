namespace Tabormat.Shared;

/// <summary>
/// The Czech sentences of the public demo that the API says when it refuses something and the pages say before anyone tries: one text for both, so the
/// notice above a disabled form and the answer of the server agree.
/// </summary>
public static class DemoTexts
{
    /// <summary>What only the demo has (the trial organization of a visitor), asked for anywhere else.</summary>
    public const string OnlyOnTheDemo = "Vlastního pořadatele na zkoušku si založíte jen v ukázce Tabormatu.";

    /// <summary>The accounts of a demo are the published ones: no registration, no new password, no deletion.</summary>
    public const string Accounts = "V ukázce se účty nezakládají ani nemění, použijte ukázkový účet.";

    /// <summary>An organizer of a demo erases no parent account (the parents of a demo are its published accounts).</summary>
    public const string ParentErasure = "V ukázce se účty rodičů nemažou.";

    public const string Team = "V ukázce se pozvánky neposílají a členství v týmu se nemění.";

    /// <summary>A demo makes no keys of the REST API: its accounts are published, a key would be everybody's.</summary>
    public const string ApiKeys = "V ukázce se klíče API nezakládají.";

    /// <summary>The mail settings of a demo stay as they are, and a demo connects to no mail server.</summary>
    public const string MailSettings = "V ukázce se nastavení pošty nemění a Tabormat se k cizím serverům nepřipojuje.";

    /// <summary>A demo signs nobody in with Google: its accounts are the published ones, and a parent's own Google account would make an account outside them.</summary>
    public const string SignIn = "V ukázce se přihlášení přes Google nenastavuje ani nepoužívá.";

    /// <summary>The home page of a demo is the catalog of its sample organization for everybody; the single event mode would take it from every visitor.</summary>
    public const string HomePage = "V ukázce se úvodní stránka nemění, ukázka vždy ukazuje celý katalog.";
}
