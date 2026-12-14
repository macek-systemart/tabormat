using System.Text.RegularExpressions;
using Tabormat.Application.Models;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Tabormat.Infrastructure.Services;

/// <summary>Applies one delivery event of the outbox dispatcher (D-095) to the database.</summary>
public interface IEmailEventProcessor
{
    /// <summary>Applies the event; a database error is thrown (the dispatcher logs it and goes on), anything about the event itself is handled here.</summary>
    Task ProcessAsync(EmailEvent emailEvent, CancellationToken cancellationToken = default);
}

/// <summary>
/// What an event of the dispatcher does (D-097): the delivery status and the provider id of the rows of the e-mail history that carry its
/// <c>MessageId</c> (a bulk e-mail has several rows with one id), and the failure of the organizer's own SMTP into its settings.
/// <list type="bullet">
/// <item>Idempotent: the same event twice leaves the same state (an e-mail sent twice after a crash between the sending and the deletion of its row).</item>
/// <item>The delivery status of an answer sent from the mailbox (<c>InboundEmailReply</c>, B-282) follows the same event as the history row does; the
/// answer of a message that is not assigned to an application has no history row and only this one, and it never raises the banner of the own SMTP.</item>
/// <item>Most events are about system and account e-mail, which has no row: no status is written. So are events of a message that is
/// long gone (the history of an application).</item>
/// <item>Order: an event is old news to the settings when the organizer verified or saved them after it happened, or when a newer failure is
/// already recorded; a success clears only a failure that is not newer than it. The history rows carry no time, so the last event applied wins
/// there (a message has one final event, a second one means it was sent again by hand).</item>
/// <item>Only the failure of the own SMTP raises the banner: an attempt of the own server that failed (<see cref="EmailEventStatus.AttemptFailed"/>), and a
/// <c>Failed</c> whose category names the own server. A refused recipient or a message that is damaged says nothing about the organizer's server.
/// The organizer is the one of the event (<see cref="EmailEvent.OrganizerId"/>), which an e-mail without a row in the history has too; an event without
/// one finds it through the history.</item>
/// </list>
/// </summary>
public sealed partial class EmailEventProcessor(TabormatDbContext db, ILogger<EmailEventProcessor> logger) : IEmailEventProcessor
{
    // The categories of a Failed that are about the organizer's server. The other ones (a refused recipient, a damaged message, retries used up) say
    // nothing about it, and a category this version does not know on a Failed is not taken for one either.
    private static readonly HashSet<string> OwnServerCategories = new(StringComparer.Ordinal)
    {
        EmailEventCategories.ConnectionFailed,
        EmailEventCategories.Timeout,
        EmailEventCategories.TlsFailed,
        EmailEventCategories.AuthenticationFailed,
        EmailEventCategories.ServerRejected,
        EmailEventCategories.ProtocolError,
        EmailEventCategories.HostNotAllowed,
        EmailEventCategories.InvalidTransport,
        EmailEventCategories.PasswordUnavailable,
        EmailEventCategories.SecretsNotConfigured
    };

    [GeneratedRegex(@"^[A-Za-z0-9]{1,50}$")]
    private static partial Regex CategoryPattern();

    // The id the sender takes from an answer of the server is short and of these characters (ProviderMessageIdParser); the event is untrusted anyway.
    [GeneratedRegex(@"^[A-Za-z0-9._=+\-]{1,128}$")]
    private static partial Regex ProviderIdPattern();

    public async Task ProcessAsync(EmailEvent emailEvent, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(emailEvent.Status) || emailEvent.MessageId == Guid.Empty)
        {
            logger.LogWarning("Ignoring an e-mail event with an unusable status or id");
            return;
        }

        var status = emailEvent.Status switch
        {
            EmailEventStatus.Sent => EmailDeliveryStatus.Sent,
            EmailEventStatus.SentViaOwnSmtp => EmailDeliveryStatus.SentViaOwnSmtp,
            EmailEventStatus.CapturedInDemo => EmailDeliveryStatus.Demo,
            _ => EmailDeliveryStatus.Failed
        };
        var providerId = emailEvent.ProviderMessageId is { } id && ProviderIdPattern().IsMatch(id) ? id : null;

        var organizerId = emailEvent.OrganizerId;
        if (emailEvent.Status != EmailEventStatus.AttemptFailed)
        {
            // An answer sent from the mailbox shows what became of it next to the e-mail it answers (B-282). Its row exists whether or not the e-mail
            // also went to the history of an application, so this is not behind the check of the history below; and again the same event twice leaves the
            // same state.
            await db.InboundEmailReplies
                .Where(r => r.EmailMessageId == emailEvent.MessageId)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.DeliveryStatus, status), cancellationToken);

            var updated = await db.ApplicationEmailLogs
                .Where(l => l.EmailMessageId == emailEvent.MessageId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(l => l.DeliveryStatus, status)
                    .SetProperty(l => l.ProviderMessageId, l => providerId ?? l.ProviderMessageId), cancellationToken);
            if (updated == 0 && organizerId is null)
            {
                // System and account e-mail through the SMTP server of the instance, or a message whose history is gone.
                return;
            }
        }

        var ownFailure = OwnServerFailureOf(emailEvent);
        if (ownFailure is null && emailEvent.Status != EmailEventStatus.SentViaOwnSmtp)
        {
            return;
        }

        organizerId ??= await db.ApplicationEmailLogs
            .Where(l => l.EmailMessageId == emailEvent.MessageId)
            .Select(l => (Guid?)l.Application.Camp.OrganizerId)
            .FirstOrDefaultAsync(cancellationToken);
        if (organizerId is null)
        {
            return;
        }

        var occurredAt = emailEvent.OccurredAt.UtcDateTime;
        if (ownFailure is not null)
        {
            var category = ownFailure;
            await db.OrganizerMailSettings
                .Where(s => s.OrganizerId == organizerId
                            && (s.VerifiedAt == null || s.VerifiedAt < occurredAt)
                            && s.UpdatedAt < occurredAt
                            && (s.LastFailureAt == null || s.LastFailureAt < occurredAt))
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.LastFailureAt, occurredAt)
                    .SetProperty(x => x.LastFailureCategory, category), cancellationToken);
        }
        else
        {
            await db.OrganizerMailSettings
                .Where(s => s.OrganizerId == organizerId && s.LastFailureAt != null && s.LastFailureAt <= occurredAt)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.LastFailureAt, (DateTime?)null)
                    .SetProperty(x => x.LastFailureCategory, (string?)null), cancellationToken);
        }
    }

    /// <summary>The category to record as the failure of the own server, or null when the event is not one (a bad category is the general one).</summary>
    internal static string? OwnServerFailureOf(EmailEvent emailEvent)
    {
        var category = emailEvent.Category is { } c && CategoryPattern().IsMatch(c) ? c : EmailEventCategories.Unknown;
        return emailEvent.Status switch
        {
            // The dispatcher raises AttemptFailed only for an attempt through the organizer's own server, so whatever its cause, it is the server's failure.
            EmailEventStatus.AttemptFailed => category,
            EmailEventStatus.Failed when OwnServerCategories.Contains(category) => category,
            _ => null
        };
    }
}
