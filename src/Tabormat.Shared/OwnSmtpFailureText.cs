namespace Tabormat.Shared;

/// <summary>
/// The words for why the organizer's own SMTP server failed (D-097): a short statement and what to do about it. The category is what the e-mail
/// worker and the test of the connection report (<c>EmailEventCategories</c> of the API); an organizer's server writes into its answers what it
/// likes, so the text of an answer is never shown, the category is. A category this version does not know (a newer worker) gets the general text.
/// </summary>
public static class OwnSmtpFailureText
{
    public sealed record Text(string Title, string Advice);

    /// <summary>
    /// The installation cannot read the stored passwords (no key, D-095): what its administrator does about it. The same for the own SMTP server and for the
    /// mailbox; an instance has no operator to write to, the one who installed it sets the key.
    /// </summary>
    public const string SecretsNotConfiguredAdvice =
        "Na této instalaci chybí klíč k uloženým heslům. Správce instalace ho nastaví v proměnné MAIL_SECRETS_KEY, nebo obnoví soubor secrets.json v datové složce ze zálohy.";

    private static readonly Text General = new(
        "Odeslání přes váš server se nepovedlo",
        "Zkontrolujte nastavení serveru a otestujte ho znovu. Pokud potíže přetrvají, podrobnosti najde správce instalace v logu aplikace.");

    private static readonly Dictionary<string, Text> Known = new(StringComparer.Ordinal)
    {
        ["ConnectionFailed"] = new("Server neodpovídá",
            "Zkontrolujte adresu serveru a port a že server přijímá spojení z internetu."),
        ["Timeout"] = new("Server neodpověděl včas",
            "Server je pomalý nebo nedostupný. Zkuste to později, případně zkontrolujte adresu a port."),
        ["TlsFailed"] = new("Zabezpečené spojení se nepovedlo",
            "Zkontrolujte zabezpečení a port: port 465 patří k SSL/TLS, porty 587 a 25 ke STARTTLS. Certifikát serveru musí být platný a patřit jménu serveru."),
        ["AuthenticationFailed"] = new("Server odmítl přihlášení",
            "Zkontrolujte uživatelské jméno a heslo. U některých poskytovatelů je potřeba zvláštní heslo pro aplikace nebo zapnuté odesílání přes SMTP."),
        ["ServerRejected"] = new("Server zprávu odmítl",
            "Server odmítl odesílatele nebo zprávu. Zkontrolujte, že adresa odesílatele patří k tomuto účtu a že z ní server dovoluje odesílat."),
        ["ProtocolError"] = new("Server neodpovídá jako server pro odchozí poštu",
            "Zkontrolujte adresu a port. Je to opravdu server pro odchozí poštu (SMTP)?"),
        ["HostNotAllowed"] = new("Tento server nelze použít",
            "Adresa je neveřejná, jméno se nenašlo nebo port není povolený. Použijte veřejné jméno serveru a port 25, 465, 587 nebo 2525."),
        ["InvalidTransport"] = new("Nastavení serveru je neúplné",
            "Doplňte server, port a adresu odesílatele a otestujte ho znovu."),
        ["PasswordUnavailable"] = new("Uložené heslo nejde přečíst",
            "Zadejte heslo znovu a nastavení otestujte."),
        ["SecretsNotConfigured"] = new("Vlastní server teď nejde použít",
            SecretsNotConfiguredAdvice),
    };

    /// <summary>The words for <paramref name="category"/>; the general text for an empty or unknown one.</summary>
    public static Text For(string? category) =>
        category is not null && Known.TryGetValue(category, out var text) ? text : General;

    /// <summary>The categories this class has words for (the tests compare them with the ones the worker can report).</summary>
    public static IReadOnlyCollection<string> KnownCategories => Known.Keys;
}
