using System.Globalization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IApiKeyNotificationService"/>
public class ApiKeyNotificationService(IEmailTemplateRenderer renderer, IEmailQueueService emailQueue) : IApiKeyNotificationService
{
    /// <summary>The system template of the notification (an account e-mail, not editable per camp).</summary>
    public const string TemplateCode = "api_key_created";

    /// <summary>The value of the header <c>X-Tabormat-Notification</c>: the mailbox guard drops what carries it (D-096).</summary>
    public const string NotificationKind = "api-key";

    private const string FallbackSubject = "Tabormat – vznikl nový klíč API";

    private static readonly CultureInfo Czech = CultureInfo.GetCultureInfo("cs-CZ");

    public async Task<bool> NotifyCreatedAsync(string email, ApiKeyResponse key, CancellationToken cancellationToken = default)
    {
        var to = email?.Trim();
        // The address of an erased account is one of a domain that does not exist.
        if (string.IsNullOrEmpty(to) || to.Any(char.IsControl) || AnonymizedAccount.IsUndeliverable(to))
        {
            return false;
        }

        var access = AccessText(key);
        var createdAt = PragueTime.ToPragueTime(key.CreatedAt).ToString("d. M. yyyy H:mm", Czech);
        var validUntil = key.ExpiresAt is { } end ? "do " + PragueTime.ToPragueTime(end).ToString("d. M. yyyy H:mm", Czech) : "dokud ho neodvoláte";
        var manageUrl = renderer.BuildApiKeysUrl();

        // A missing template must not lose the notice: plain fallback text, as the other account e-mails do.
        var (rendered, _, status) = await renderer.RenderAsync(TemplateCode, Guid.Empty, new Dictionary<string, string>
        {
            ["keyName"] = key.Name,
            ["access"] = access,
            ["createdAt"] = createdAt,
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
                    $"Ve vašem Tabormatu vznikl klíč API „{key.Name}“ ({createdAt}). Smí: {access}. Platí {validUntil}. "
                    + $"Pokud jste ho nezaložili vy, hned ho odvolejte a změňte si heslo: {manageUrl}"),
            Priority = 1,
            Headers = new Dictionary<string, string>
            {
                ["Auto-Submitted"] = "auto-generated",
                [InboundMailRules.NotificationHeader] = NotificationKind
            }
        }, cancellationToken);
    }

    /// <summary>What a key may do, in the words of the e-mail and of the audit.</summary>
    public static string AccessText(ApiKeyResponse key) =>
        (key.Access == ApiKeyAccess.Write ? "čtení a zápis" : "jen čtení") + (key.SensitiveData ? ", včetně citlivých údajů" : ", bez citlivých údajů");
}
