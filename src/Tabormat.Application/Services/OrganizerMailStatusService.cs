using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IOrganizerMailStatusService"/>
public class OrganizerMailStatusService : IOrganizerMailStatusService
{
    public const string OrganizerNotFound = "Pořadatel nenalezen.";

    /// <summary>How far back the failed deliveries are counted.</summary>
    public const int FailedDeliveryDays = 30;

    private readonly IOrganizerRepository _organizers;
    private readonly IInboxRepository _inbox;
    private readonly IOrganizerMailSettingsRepository _settings;
    private readonly IOrganizerMailboxRepository _mailboxes;
    private readonly ISecretProtector _secrets;
    private readonly TimeProvider _timeProvider;

    public OrganizerMailStatusService(
        IOrganizerRepository organizers,
        IInboxRepository inbox,
        IOrganizerMailSettingsRepository settings,
        IOrganizerMailboxRepository mailboxes,
        ISecretProtector secrets,
        TimeProvider timeProvider)
    {
        _organizers = organizers;
        _inbox = inbox;
        _settings = settings;
        _mailboxes = mailboxes;
        _secrets = secrets;
        _timeProvider = timeProvider;
    }

    public async Task<(OrganizerMailStatusResponse? Response, string? Error, int StatusCode)> GetForCallerAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var organizer = await _organizers.GetByIdAsync(organizerId, cancellationToken);
        if (organizer is null)
        {
            return (null, OrganizerNotFound, 404);
        }

        var access = ResourceAccess.ForOrganizer(organizer, new Caller(userId, isAdmin), AccessIntent.Read);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        return (await BuildAsync(organizerId, cancellationToken), null, 200);
    }

    private async Task<OrganizerMailStatusResponse> BuildAsync(Guid organizerId, CancellationToken cancellationToken)
    {
        var counts = await _inbox.GetStatusCountsAsync(organizerId, cancellationToken);
        var settings = await _settings.GetReadOnlyByOrganizerIdAsync(organizerId, cancellationToken);
        var mailbox = await _mailboxes.GetReadOnlyByOrganizerIdAsync(organizerId, cancellationToken);
        var mailboxState = StateOf(mailbox);
        var failedDeliveries = await _inbox.CountFailedDeliveriesAsync(
            organizerId, _timeProvider.GetUtcNow().UtcDateTime.AddDays(-FailedDeliveryDays), cancellationToken);

        return new OrganizerMailStatusResponse
        {
            MessageCount = counts.MessageCount,
            UnassignedCount = counts.UnassignedCount,
            UnreadCount = counts.UnreadCount,
            ArchivedCount = counts.ArchivedCount,
            LastReceivedAt = counts.LastReceivedAt,
            PendingMessageCount = counts.PendingMessageCount,
            FailedMessageCount = counts.FailedMessageCount,
            OwnSmtpActive = settings is not null && _secrets.IsConfigured && OrganizerMailSettingsRules.UsesOwnSmtp(settings),
            OwnSmtpLastFailureAt = settings?.LastFailureAt,
            OwnSmtpLastFailureCategory = settings?.LastFailureCategory,
            FailedDeliveryCount = failedDeliveries,
            NotifyOnNewMail = settings?.NotifyOnNewMail ?? true,
            MailboxState = mailboxState,
            MailboxProtocol = mailbox?.Protocol,
            // Only a category and a time are copied from the mailbox: its server, user, folder and password never reach this response (the admin does not see where
            // the organizer's mail lives), and a category that is left over from a test of a mailbox that is not running is not a failure of the download.
            MailboxLastFailureCategory = mailboxState is MailboxDownloadState.Failing or MailboxDownloadState.DisabledByPlatform ? mailbox!.LastErrorCategory : null,
            MailboxLastSuccessAt = mailbox?.LastSuccessAt
        };
    }

    // The states of the organizer's card of the mailbox, in the same order of precedence.
    private static MailboxDownloadState StateOf(OrganizerMailbox? mailbox) =>
        mailbox is null ? MailboxDownloadState.NotSet
        : mailbox.DisabledReason is not null ? MailboxDownloadState.DisabledByPlatform
        : !mailbox.Enabled ? MailboxDownloadState.Off
        : mailbox.VerifiedAt is null || mailbox.BaselineAt is null ? MailboxDownloadState.NotVerified
        : mailbox.LastErrorCategory is not null ? MailboxDownloadState.Failing
        : MailboxDownloadState.Running;
}
