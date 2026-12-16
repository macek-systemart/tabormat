using System.Globalization;
using Microsoft.Extensions.Logging;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Domain.Entities;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IInboxNotificationService"/>
public class InboxNotificationService : IInboxNotificationService
{
    /// <summary>The system template of the notification (an account e-mail, not editable per camp).</summary>
    public const string TemplateCode = "inbox_new_mail_organizer";

    /// <summary>The value of the header <c>X-Tabormat-Notification</c>: the mailbox guard drops what carries it (D-096).</summary>
    public const string NotificationKind = "inbox-new-mail";

    /// <summary>One notification per organizer in this time; the mail that comes meanwhile is counted in the next one.</summary>
    public static readonly TimeSpan MinInterval = TimeSpan.FromMinutes(30);

    private const string FallbackSubject = "Tabormat – ve schránce je nová pošta";

    private readonly IOrganizerRepository _organizers;
    private readonly IOrganizerMailSettingsRepository _settings;
    private readonly IInboxRepository _inbox;
    private readonly IEmailTemplateRenderer _renderer;
    private readonly IEmailQueueService _emailQueue;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<InboxNotificationService> _logger;

    public InboxNotificationService(
        IOrganizerRepository organizers,
        IOrganizerMailSettingsRepository settings,
        IInboxRepository inbox,
        IEmailTemplateRenderer renderer,
        IEmailQueueService emailQueue,
        TimeProvider timeProvider,
        ILogger<InboxNotificationService> logger)
    {
        _organizers = organizers;
        _settings = settings;
        _inbox = inbox;
        _renderer = renderer;
        _emailQueue = emailQueue;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<InboxNotificationOutcome> NotifyNewMailAsync(InboundEmail email, CancellationToken cancellationToken = default)
    {
        // An automatic message answered by an automatic message is how mail loops start.
        if (email.IsAutomatic)
        {
            return InboxNotificationOutcome.Automatic;
        }

        var organizer = await _organizers.GetByIdAsync(email.OrganizerId, cancellationToken);
        var to = organizer?.ContactEmail?.Trim();
        // An address of the reserved domain .invalid (AnonymizedAccount) cannot be delivered: nothing is claimed or queued for it.
        if (organizer is null || string.IsNullOrEmpty(to) || to.Any(char.IsControl) || AnonymizedAccount.IsUndeliverable(to))
        {
            return InboxNotificationOutcome.NoRecipient;
        }

        // No row = never saved anything = the default, which is on.
        var settings = await _settings.GetReadOnlyByOrganizerIdAsync(email.OrganizerId, cancellationToken);
        if (settings is { NotifyOnNewMail: false })
        {
            return InboxNotificationOutcome.Disabled;
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (!await _settings.TryClaimNewMailNotificationAsync(email.OrganizerId, now, MinInterval, cancellationToken))
        {
            return InboxNotificationOutcome.Throttled;
        }

        try
        {
            var unread = await _inbox.CountUnreadAsync(email.OrganizerId, cancellationToken: cancellationToken);
            var inboxUrl = _renderer.BuildOrganizerInboxUrl();
            var settingsUrl = _renderer.BuildOrganizerMailSettingsUrl();
            var unreadText = unread.ToString(CultureInfo.InvariantCulture);

            // A missing template must not lose the notification: plain fallback text, as the other account e-mails do.
            var (rendered, _, status) = await _renderer.RenderAsync(TemplateCode, Guid.Empty, new Dictionary<string, string>
            {
                ["organizerName"] = organizer.OrganizationName,
                ["unreadCount"] = unreadText,
                ["inboxUrl"] = inboxUrl,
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
                    : EmailHtml.TextToHtml($"Do vaší schránky v Tabormatu přišla nová pošta. Nepřečtených zpráv: {unreadText}. Schránka: {inboxUrl}"),
                Headers = new Dictionary<string, string>
                {
                    ["Auto-Submitted"] = "auto-generated",
                    [InboundMailRules.NotificationHeader] = NotificationKind
                }
            }, cancellationToken);

            if (queued)
            {
                return InboxNotificationOutcome.Sent;
            }
        }
        catch
        {
            await ReleaseAsync(email.OrganizerId, now);
            throw;
        }

        await ReleaseAsync(email.OrganizerId, now);
        return InboxNotificationOutcome.NotQueued;
    }

    // The interval is given back when nothing was sent, so the next message of the mailbox notifies instead of waiting for it to run out.
    private async Task ReleaseAsync(Guid organizerId, DateTime claimedAt)
    {
        try
        {
            await _settings.ReleaseNewMailNotificationAsync(organizerId, claimedAt, CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning("The notification interval of organizer {OrganizerId} could not be given back ({ExceptionType})", organizerId, ex.GetType().Name);
        }
    }
}
