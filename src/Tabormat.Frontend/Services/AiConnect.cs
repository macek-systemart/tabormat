using Tabormat.Frontend.Components.Layout;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Services;

/// <summary>One suggested instruction for the AI application (<c>/ai-asistent</c>): what to ask, ready to copy.</summary>
public sealed record AiSamplePrompt(string Key, string Title, string Text);

/// <summary>
/// What the tab <c>/ai-asistent</c> tells the user (D-108, D-119): the address of the MCP server, the ways to add it to Claude, ChatGPT and Claude Code, and
/// instructions to start with. Kept out of the markup so the exact strings people copy are tested.
/// </summary>
public static class AiConnect
{
    /// <summary>
    /// The name the user sees in the AI application for this server: the short name of the organization of the instance, its name, or the name of the software
    /// (the end of the title of every page, <see cref="AppPageTitle.Suffix"/>), the same name the texts of the AI pages call the application.
    /// </summary>
    public static string ConnectorName(InstanceInfoResponse? instance) => AppPageTitle.Suffix(instance);

    /// <summary>
    /// The MCP server of the API: <c>{api}/mcp</c> (D-108). The frontend knows the origin of the API from its configuration, and the API's own
    /// <c>PublicUrls:Api</c> (the issuer, which the resource of the server is built from) is that same origin in every deployment; an e2e test compares the two.
    /// </summary>
    public static string McpUrl(string apiBaseUrl) => $"{apiBaseUrl.TrimEnd('/')}/mcp";

    /// <summary>
    /// The address that opens Claude with the dialog „Add custom connector“ filled in. The name of the connector and the server address are encoded into the
    /// query: the name of an organization may hold an <c>&amp;</c>, a space or letters with accents.
    /// </summary>
    public static string ClaudeConnectorLink(string mcpUrl, string connectorName) =>
        $"https://claude.ai/customize/connectors?modal=add-custom-connector&connectorName={Uri.EscapeDataString(connectorName)}&connectorUrl={Uri.EscapeDataString(mcpUrl)}";

    /// <summary>
    /// The command that adds the server to Claude Code (the transport of an HTTP server, the name the tool is listed under). The name stays <c>tabormat</c> on every
    /// instance: it is an identifier the user types in <c>/mcp</c>, not a name for the eyes.
    /// </summary>
    public static string ClaudeCodeCommand(string mcpUrl) => $"claude mcp add --transport http tabormat {mcpUrl}";

    /// <summary>What the connection gives: the words of the access of a connected application, as the list of connected applications and the consent page say them.</summary>
    public static string AccessLabel(McpAccess access) => access == McpAccess.Write ? "Čtení i zápis" : "Jen čtení";

    /// <summary>How many of the latest actions of the AI the tab lists (B-359): no paging and no filter, the audit itself keeps them for half a year.</summary>
    public const int RecentActionsCount = 20;

    /// <summary>The tool as the user knows it: its title in Czech, or the technical name of a tool the server does not have any more.</summary>
    public static string ActionName(McpAuditEntryResponse entry) => string.IsNullOrWhiteSpace(entry.ToolTitle) ? entry.Tool : entry.ToolTitle;

    /// <summary>
    /// How an action of the AI ended, for the list of the latest actions (B-359, D-120): what a call that succeeded was (a preview, a draft of a reply, nothing changed),
    /// why one was refused (it ran nothing, which the colour and the icon of the row already say), and for a call that failed only that the state is to be checked, because a call
    /// that failed half way may have changed something (A3, B-405). The wording of every reason is <see cref="McpAuditReasons"/>, and a test walks the list.
    /// </summary>
    public static string ActionResult(McpAuditEntryResponse entry) => entry.Outcome switch
    {
        McpAuditOutcome.Ok when entry.Reason == McpAuditReasons.DryRun => "Jen náhled",
        McpAuditOutcome.Ok when entry.Reason == McpAuditReasons.Draft => "Uloženo jako koncept",
        McpAuditOutcome.Ok when entry.Reason == McpAuditReasons.Proposal => "Uloženo jako návrh",
        McpAuditOutcome.Ok when entry.Reason == McpAuditReasons.AutoApplied => "Návrh použit automaticky",
        McpAuditOutcome.Ok when entry.Affected < 1 => "Nic se nezměnilo",
        McpAuditOutcome.Ok when entry.Affected > 1 => $"Hotovo, změněno položek: {entry.Affected}",
        McpAuditOutcome.Ok => "Hotovo",
        McpAuditOutcome.Error => "Nepovedlo se. Zkontrolujte stav v aplikaci.",
        McpAuditOutcome.Rejected => $"Odmítnuto: {RefusalReason(entry.Reason)}",
        _ => entry.Outcome.ToString(),
    };

    /// <summary>The sentence that says why a call was refused; a reason this page does not know is "nepovolená akce" (a test makes sure none of <see cref="McpAuditReasons.Refused"/> is that).</summary>
    public static string RefusalReason(string? reason) => reason switch
    {
        McpAuditReasons.Scope => "aplikace má jen čtení",
        McpAuditReasons.Role => "váš účet tento nástroj nesmí použít",
        McpAuditReasons.NoGrant => "připojení aplikace už neplatí",
        McpAuditReasons.Budget => "příliš mnoho změn za krátkou dobu",
        McpAuditReasons.EmailBudget => "příliš mnoho e-mailů za krátkou dobu",
        McpAuditReasons.BulkCap => "příliš mnoho položek najednou",
        McpAuditReasons.EmptyList => "nebyla zadána žádná položka",
        McpAuditReasons.BirthNumber => "text obsahuje rodné číslo, to se zadává jen v aplikaci",
        McpAuditReasons.ForeignAccount => "text obsahuje cizí číslo účtu",
        McpAuditReasons.ForeignLink => "text obsahuje odkaz na jiný web",
        McpAuditReasons.HiddenCharacter => "text obsahuje neviditelný znak",
        McpAuditReasons.ApprovalForbidden => "dokument schvaluje jen člověk v aplikaci",
        McpAuditReasons.ForeignSender => "přílohu od jiného odesílatele ukládá jen člověk v aplikaci",
        McpAuditReasons.PreviewRequired => "hromadná akce bez náhledu",
        McpAuditReasons.PreviewChanged => "stav se od náhledu změnil",
        McpAuditReasons.PreviewUsed => "náhled už byl jednou použit",
        McpAuditReasons.UnknownTool => "nástroj, který aplikace nezná",
        McpAuditReasons.ToolDisabled => "nástroj je vypnutý v nastavení AI asistenta",
        _ => "nepovolená akce",
    };

    /// <summary>How many of the latest actions the tab shows before „Zobrazit další“ (B-401); the rest are loaded and one click away.</summary>
    public const int RecentActionsShown = 5;

    /// <summary>
    /// Instructions to start with, by the role of the user (the most frequent tasks of an organizer and of a parent that an analysis of the mail
    /// of a real camp found). What the AI manages depends on the tools of the server and on the access the user gave; the page says so.
    /// An instruction that names where to look calls the application by <paramref name="appName"/>, the name of its connector in the AI application
    /// (<see cref="ConnectorName"/>).
    /// </summary>
    public static IReadOnlyList<AiSamplePrompt> SamplePrompts(UserRole role, string appName) => role switch
    {
        UserRole.Parent =>
        [
            new("missing", "Co mi chybí k přihlášce?",
                "Co mi ještě chybí k přihlášce mého dítěte? Projdi všechny moje přihlášky a řekni, co mám doplnit a do kdy."),
            new("arrival", "Kdy a kam dítě přivézt?",
                "Kdy a kam mám dítě přivézt na akci a kdy si ho mám vyzvednout? Napiš to pro každou moji přihlášku zvlášť."),
            new("payments", "Mám vše zaplaceno?",
                "Mám všechno zaplaceno? Vypiš faktury k mým přihláškám, jejich splatnost a jestli jsou uhrazené."),
        ],
        UserRole.Organizer =>
        [
            new("mail", "Projdi novou poštu a navrhni přiřazení",
                $"Projdi novou poštu v aplikaci {appName} a ke každé zprávě navrhni, ke které přihlášce patří a co s ní udělat. Nejasné nech na mně."),
            new("deadlines", "Kdo nemá posudek nebo zaplaceno 7 dní před akcí?",
                "Kdo nemá 7 dní před začátkem akce odevzdaný posudek nebo zaplacenou fakturu? Udělej mi seznam podle akcí."),
            new("reply", "Připrav koncept odpovědi rodiči",
                "Připrav koncept odpovědi na zprávu od rodiče, který se ptá, co mu chybí k přihlášce. Koncept jen ulož, neodesílej ho."),
            new("waiting", "Co čeká na moji odpověď?",
                "Na které zprávy jsem neodpověděl(a) déle než 3 dny? Seřaď je od nejstarší."),
            new("reminders", "Připrav upomínky",
                "Připrav upomínky k fakturám po splatnosti a ukaž mi je jen jako náhled. Odeslání nechám na sobě."),
        ],
        _ => [],
    };
}
