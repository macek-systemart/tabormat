using System.Globalization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Shared;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IAiAutoApplyNotificationService"/>
public class AiAutoApplyNotificationService(IEmailTemplateRenderer renderer, IEmailQueueService emailQueue) : IAiAutoApplyNotificationService
{
    /// <summary>The system template of the notification (an account e-mail, not editable per camp).</summary>
    public const string TemplateCode = "ai_auto_apply_enabled";

    /// <summary>The value of the header <c>X-Tabormat-Notification</c>: the mailbox guard drops what carries it (D-096).</summary>
    public const string NotificationKind = "ai-auto-apply";

    /// <summary>The path of the page of the tools of the AI assistant, under the page of the assistant.</summary>
    public const string SettingsPath = "/nastroje";

    private const string FallbackSubject = "Tabormat – návrhy AI se teď použijí automaticky";

    public async Task<bool> NotifyEnabledAsync(string email, DateTime enabledAtUtc, CancellationToken cancellationToken = default)
    {
        var to = email?.Trim();
        // The address of an erased account is one of a domain that does not exist.
        if (string.IsNullOrEmpty(to) || to.Any(char.IsControl) || AnonymizedAccount.IsUndeliverable(to))
        {
            return false;
        }

        var enabledAt = PragueTime.ToPragueTime(enabledAtUtc).ToString("d. M. yyyy H:mm", CultureInfo.GetCultureInfo("cs-CZ"));
        var settingsUrl = renderer.BuildAiAssistantUrl() + SettingsPath;

        // A missing template must not lose the notice: plain fallback text, as the other account e-mails do.
        var (rendered, _, status) = await renderer.RenderAsync(TemplateCode, Guid.Empty, new Dictionary<string, string>
        {
            ["enabledAt"] = enabledAt,
            ["settingsUrl"] = settingsUrl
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
                    $"Ve vašem Tabormatu se zapnulo automatické použití návrhů AI ({enabledAt}). Návrh AI asistenta, který mění jen texty a nemá varování, "
                    + "se od teď použije bez vašeho kliknutí a k rodičům se dostane bez kontroly člověka. "
                    + $"Pokud jste to nezapnuli vy, vypněte to hned a změňte si heslo: {settingsUrl}"),
            Priority = 1,
            Headers = new Dictionary<string, string>
            {
                ["Auto-Submitted"] = "auto-generated",
                [InboundMailRules.NotificationHeader] = NotificationKind
            }
        }, cancellationToken);
    }
}
