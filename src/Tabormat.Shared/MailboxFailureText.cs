namespace Tabormat.Shared;

/// <summary>
/// The categories of why the download of an organizer's own mailbox failed (E5, D-100). The server of the organizer writes into its answers
/// what it likes, so the text of an answer never leaves the poller: the category is all the log, the database and the organizer get.
/// </summary>
public static class MailboxFailureCategories
{
    /// <summary>The server did not answer, refused or dropped the connection.</summary>
    public const string ConnectionFailed = "ConnectionFailed";

    /// <summary>No answer within the time limit.</summary>
    public const string Timeout = "Timeout";

    /// <summary>TLS failed: an untrusted or wrong certificate, a failed handshake, STARTTLS not offered.</summary>
    public const string TlsFailed = "TlsFailed";

    /// <summary>The server refused the login.</summary>
    public const string AuthenticationFailed = "AuthenticationFailed";

    /// <summary>The server answered a command with an error.</summary>
    public const string ServerRejected = "ServerRejected";

    /// <summary>The server does not speak the protocol the way the client expects.</summary>
    public const string ProtocolError = "ProtocolError";

    /// <summary>The host or the port is not allowed (a private address or an unusual port).</summary>
    public const string HostNotAllowed = "HostNotAllowed";

    /// <summary>IMAP: the folder does not exist.</summary>
    public const string FolderNotFound = "FolderNotFound";

    /// <summary>POP3: the server has no UIDL command, so the messages cannot be told apart.</summary>
    public const string UidlNotSupported = "UidlNotSupported";

    /// <summary>POP3: the mailbox holds more messages than the platform follows (a separate mailbox or IMAP is the way).</summary>
    public const string MailboxTooLarge = "MailboxTooLarge";

    /// <summary>The server sent more in one round (the log-in, the listings, the searches, the messages) than the platform reads.</summary>
    public const string AnswerTooLarge = "AnswerTooLarge";

    /// <summary>IMAP: the server renumbers the folder (UIDVALIDITY) again and again, so the new messages cannot be told from the old ones.</summary>
    public const string UidValidityUnstable = "UidValidityUnstable";

    /// <summary>The stored password cannot be read (the key is gone or the text is damaged): only entering it again helps.</summary>
    public const string PasswordUnavailable = "PasswordUnavailable";

    /// <summary>The platform has no key for the passwords (<c>MailSecrets:Key</c>).</summary>
    public const string SecretsNotConfigured = "SecretsNotConfigured";

    /// <summary>A failure on the platform's side (the database, the disk), not the organizer's server: tried again, never counted against the mailbox.</summary>
    public const string LocalError = "LocalError";

    public const string Unknown = "Unknown";

    /// <summary>
    /// Whether a failure of this category counts towards the failures after which the download is switched off. Only what the organizer's own
    /// server or settings caused: the platform's own problems (the database is away, the key is missing or was changed) must never switch off every
    /// mailbox. An unreadable password is among them: it costs no connection, so it is tried again at the usual interval, and the organizer sees why.
    /// </summary>
    public static bool CountsAsFailure(string category) =>
        category is not (LocalError or SecretsNotConfigured or PasswordUnavailable);
}

/// <summary>Why the download of a mailbox is switched off by the platform (<c>DisabledReason</c>).</summary>
public static class MailboxDisabledReasons
{
    /// <summary>The server failed in a row so many times that the platform stopped trying.</summary>
    public const string TooManyFailures = "TooManyFailures";
}

/// <summary>
/// The words for why the download of the organizer's own mailbox failed: a short statement and what to do about it. A category this version does
/// not know (a newer server) gets the general text.
/// </summary>
public static class MailboxFailureText
{
    public sealed record Text(string Title, string Advice);

    private static readonly Text General = new(
        "Stažení pošty se nepovedlo",
        "Zkontrolujte nastavení schránky a otestujte ji znovu. Pokud potíže přetrvají, podrobnosti najde správce instalace v logu aplikace.");

    private static readonly Dictionary<string, Text> Known = new(StringComparer.Ordinal)
    {
        [MailboxFailureCategories.ConnectionFailed] = new("Server neodpovídá",
            "Zkontrolujte adresu serveru a port a že server přijímá spojení z internetu."),
        [MailboxFailureCategories.Timeout] = new("Server neodpověděl včas",
            "Server je pomalý nebo nedostupný. Zkuste to později, případně zkontrolujte adresu a port."),
        [MailboxFailureCategories.TlsFailed] = new("Zabezpečené spojení se nepovedlo",
            "Zkontrolujte zabezpečení a port: porty 993 (IMAP) a 995 (POP3) patří k SSL/TLS, porty 143 a 110 ke STARTTLS. Certifikát serveru musí být platný a patřit jménu serveru."),
        [MailboxFailureCategories.AuthenticationFailed] = new("Server odmítl přihlášení",
            "Zkontrolujte uživatelské jméno a heslo. U Gmailu a některých dalších poskytovatelů je potřeba heslo pro aplikace a zapnutý přístup přes IMAP nebo POP3."),
        [MailboxFailureCategories.ServerRejected] = new("Server odmítl příkaz",
            "Server odpověděl chybou. Zkontrolujte, že je přístup přes IMAP nebo POP3 u vašeho poskytovatele zapnutý."),
        [MailboxFailureCategories.ProtocolError] = new("Server neodpovídá jako server pro příchozí poštu",
            "Zkontrolujte adresu, port a zvolený protokol. Je to opravdu server IMAP, nebo POP3?"),
        [MailboxFailureCategories.HostNotAllowed] = new("Tento server nelze použít",
            "Adresa je neveřejná, jméno se nenašlo nebo port není povolený. Použijte veřejné jméno serveru a port 993 nebo 143 (IMAP), 995 nebo 110 (POP3)."),
        [MailboxFailureCategories.FolderNotFound] = new("Složka neexistuje",
            "Složka se ve schránce nenašla. Zkontrolujte její název, velká a malá písmena se rozlišují."),
        [MailboxFailureCategories.UidlNotSupported] = new("Server neumí POP3 UIDL",
            "Bez něj nejde poznat, které zprávy už jsou stažené. Přepněte schránku na IMAP, nebo použijte jinou schránku, jejíž server UIDL umí."),
        [MailboxFailureCategories.MailboxTooLarge] = new("Schránka má příliš mnoho zpráv",
            "Pro stahování přes POP3 je ve schránce moc zpráv. Použijte IMAP s vlastní složkou pro poštu k táborům, nebo samostatnou schránku jen pro ni."),
        [MailboxFailureCategories.AnswerTooLarge] = new("Server poslal příliš dlouhou odpověď",
            "Odpověď serveru byla delší, než aplikace při stahování přijme. Stává se to u složky nebo schránky s obrovským množstvím zpráv: použijte samostatnou složku nebo schránku jen pro poštu k táborům."),
        [MailboxFailureCategories.UidValidityUnstable] = new("Server pořád mění číslování složky",
            "Server při každém spojení hlásí jiné číslování zpráv, a proto nejde poznat, které jsou nové. Zvolte jinou složku, nebo jinou schránku."),
        [MailboxFailureCategories.PasswordUnavailable] = new("Uložené heslo nejde přečíst",
            "Zadejte heslo znovu a schránku otestujte."),
        [MailboxFailureCategories.SecretsNotConfigured] = new("Stahování pošty teď nejde použít",
            OwnSmtpFailureText.SecretsNotConfiguredAdvice),
        [MailboxFailureCategories.LocalError] = new("Chyba aplikace",
            "Stahování se zkusí znovu. Pokud potíže přetrvají, podrobnosti najde správce instalace v logu aplikace."),
    };

    /// <summary>The words for <paramref name="category"/>; the general text for an empty or unknown one.</summary>
    public static Text For(string? category) =>
        category is not null && Known.TryGetValue(category, out var text) ? text : General;

    public static IReadOnlyCollection<string> KnownCategories => Known.Keys;
}
