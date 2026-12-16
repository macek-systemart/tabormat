using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Shared;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IMailboxDisabledNotificationService"/>
public class MailboxDisabledNotificationService : IMailboxDisabledNotificationService
{
    /// <summary>The system template of the notification (an account e-mail, not editable per camp).</summary>
    public const string TemplateCode = "mailbox_download_disabled_organizer";

    /// <summary>The value of the header <c>X-Tabormat-Notification</c>: the mailbox guard drops what carries it (D-096).</summary>
    public const string NotificationKind = "mailbox-disabled";

    private const string FallbackSubject = "Tabormat – vypnuli jsme stahování pošty z vaší schránky";

    private readonly IOrganizerRepository _organizers;
    private readonly IEmailTemplateRenderer _renderer;
    private readonly IEmailQueueService _emailQueue;

    public MailboxDisabledNotificationService(
        IOrganizerRepository organizers,
        IEmailTemplateRenderer renderer,
        IEmailQueueService emailQueue)
    {
        _organizers = organizers;
        _renderer = renderer;
        _emailQueue = emailQueue;
    }

    public async Task<MailboxDisabledNotificationOutcome> NotifyDisabledAsync(
        Guid organizerId, string? failureCategory, CancellationToken cancellationToken = default)
    {
        var organizer = await _organizers.GetByIdAsync(organizerId, cancellationToken);
        var to = organizer?.ContactEmail?.Trim();
        // An address of the reserved domain .invalid (AnonymizedAccount) cannot be delivered.
        if (organizer is null || string.IsNullOrEmpty(to) || to.Any(char.IsControl) || AnonymizedAccount.IsUndeliverable(to))
        {
            return MailboxDisabledNotificationOutcome.NoRecipient;
        }

        // The words of the category are all that is said of the failure: never the host, the user, the folder or what the server answered.
        var failure = MailboxFailureText.For(failureCategory);
        var settingsUrl = _renderer.BuildOrganizerMailSettingsUrl();

        // A missing template must not lose the notification: plain fallback text, as the other account e-mails do.
        var (rendered, _, status) = await _renderer.RenderAsync(TemplateCode, Guid.Empty, new Dictionary<string, string>
        {
            ["organizerName"] = organizer.OrganizationName,
            ["failureTitle"] = failure.Title,
            ["failureAdvice"] = failure.Advice,
            ["settingsUrl"] = settingsUrl
        }, cancellationToken);

        var queued = await _emailQueue.PublishEmailAsync(new EmailMessage
        {
            TemplateCode = TemplateCode,
            NoticeToOrganizerId = organizer.Id,
            To = to,
            ToName = to,
            Subject = status == 200 && rendered is not null ? rendered.Subject : FallbackSubject,
            Body = status == 200 && rendered is not null
                ? rendered.Body
                : EmailHtml.TextToHtml(
                    $"Tabormat vypnul stahování pošty z vaší schránky, protože opakovaně selhalo. Poslední chyba: {failure.Title}. {failure.Advice} "
                    + $"Stahování zapnete znovu v nastavení pošty: {settingsUrl}"),
            Headers = new Dictionary<string, string>
            {
                ["Auto-Submitted"] = "auto-generated",
                [InboundMailRules.NotificationHeader] = NotificationKind
            }
        }, cancellationToken);

        return queued ? MailboxDisabledNotificationOutcome.Sent : MailboxDisabledNotificationOutcome.NotQueued;
    }
}
