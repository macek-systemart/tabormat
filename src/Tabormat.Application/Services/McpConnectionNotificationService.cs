using System.Globalization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Shared;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IMcpConnectionNotificationService"/>
public class McpConnectionNotificationService(IEmailTemplateRenderer renderer, IEmailQueueService emailQueue) : IMcpConnectionNotificationService
{
    /// <summary>The system template of the notification (an account e-mail, not editable per camp).</summary>
    public const string TemplateCode = "mcp_connection_created";

    /// <summary>The value of the header <c>X-Tabormat-Notification</c>: the mailbox guard drops what carries it (D-096).</summary>
    public const string NotificationKind = "mcp-connection";

    // Without the name of the organization, as the other account e-mails write their fallback: it is the text for a template that cannot be rendered, so it looks
    // nothing up.
    private const string FallbackSubject = "K vašemu účtu se připojila AI aplikace";

    public static string AccessText(McpAccess access) => access == McpAccess.Write ? "čtení a zápis" : "čtení";

    // The template (B-370, D-120) has a variable of its own for each thing it says about the application; the words are chosen here so a template can only
    // arrange them: "je {{verified}} a {{source}}", "vrátila na {{returnHost}}", "platí do {{validUntil}}".

    /// <summary>The client is a verified vendor or not, the word that goes after "je": <c>ověřená</c> or <c>neověřená</c>.</summary>
    public static string VerifiedText(McpConnectionDetails details) => details.Verified ? "ověřená" : "neověřená";

    /// <summary>Where the data of the client came from, after "a": its metadata document at a host, or that it registered itself.</summary>
    public static string SourceText(McpConnectionDetails details) =>
        details.ClientIdHost is { Length: > 0 } host ? $"údaje o ní jsou z adresy {host}" : "zaregistrovala se sama";

    /// <summary>Where the code of the consent was sent, after "na": the computer of the user (a loopback address) or the host.</summary>
    public static string ReturnHostText(McpConnectionDetails details) =>
        details.ReturnsToThisComputer ? "tento počítač" : details.ReturnHost.Length > 0 ? details.ReturnHost : "neznámé místo";

    /// <summary>The day the connection ends, a Prague date.</summary>
    public static string ValidUntilText(McpConnectionDetails details) =>
        PragueTime.ToPragueTime(details.ValidUntilUtc).ToString("d. M. yyyy", CultureInfo.GetCultureInfo("cs-CZ"));

    public async Task<bool> NotifyConnectedAsync(
        string email, string clientName, McpAccess access, DateTime connectedAtUtc, McpConnectionDetails details, CancellationToken cancellationToken = default)
    {
        var to = email?.Trim();
        // The address of an erased account is one of a domain that does not exist.
        if (string.IsNullOrEmpty(to) || to.Any(char.IsControl) || AnonymizedAccount.IsUndeliverable(to))
        {
            return false;
        }

        var accessText = AccessText(access);
        var connectedAt = PragueTime.ToPragueTime(connectedAtUtc).ToString("d. M. yyyy H:mm", CultureInfo.GetCultureInfo("cs-CZ"));
        var verified = VerifiedText(details);
        var source = SourceText(details);
        var returnHost = ReturnHostText(details);
        var validUntil = ValidUntilText(details);
        var manageUrl = renderer.BuildAiAssistantUrl();

        // A missing template must not lose the notice: plain fallback text, as the other account e-mails do.
        var (rendered, _, status) = await renderer.RenderAsync(TemplateCode, Guid.Empty, new Dictionary<string, string>
        {
            ["clientName"] = clientName,
            ["access"] = accessText,
            ["connectedAt"] = connectedAt,
            ["verified"] = verified,
            ["source"] = source,
            ["returnHost"] = returnHost,
            ["validUntil"] = validUntil,
            ["manageUrl"] = manageUrl
        }, cancellationToken);

        return await emailQueue.PublishEmailAsync(new EmailMessage
        {
            TemplateCode = TemplateCode,
            To = to,
            ToName = to,
            Subject = status == 200 && rendered is not null ? rendered.Subject : FallbackSubject,
            Body = status == 200 && rendered is not null
                ? rendered.Body
                : EmailHtml.TextToHtml(
                    $"K vašemu účtu se připojila AI aplikace {clientName} s oprávněním {accessText} ({connectedAt}). "
                    + $"O aplikaci víme: je {verified} a {source}. Po vašem souhlasu se vrátila na {returnHost}. Připojení platí do {validUntil}. "
                    + $"Pokud jste ji nepřipojili vy, odpojte ji hned v přehledu připojených aplikací a změňte si heslo: {manageUrl}"),
            Priority = 1,
            Headers = new Dictionary<string, string>
            {
                ["Auto-Submitted"] = "auto-generated",
                [InboundMailRules.NotificationHeader] = NotificationKind
            }
        }, cancellationToken);
    }
}
