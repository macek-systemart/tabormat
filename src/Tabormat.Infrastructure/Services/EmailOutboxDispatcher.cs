using System.Runtime.ExceptionServices;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tabormat.Application.Models;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.MailSending;

namespace Tabormat.Infrastructure.Services;

public interface IEmailOutboxDispatcher
{
    /// <summary>Sends the due messages of the outbox; returns how many it handled (sent, deferred, parked or failed).</summary>
    Task<int> DispatchPendingAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Sends the e-mails of the outbox directly, one after another: claim a message with a lease (a short transaction, <c>FOR UPDATE SKIP LOCKED</c>; the
/// row lock is gone before anything is sent), send it, write the outcome. Two dispatchers (two API instances, e.g. during a deploy) never send the same
/// message at once: the one that claims it holds the lease, the other skips it. A dispatcher that dies while handling a message leaves a lease that runs out, and the
/// message is sent again (delivery is at least once: a crash between the SMTP server accepting the message and the deletion of its row sends it twice).
/// <list type="bullet">
/// <item>The route (the organizer's own SMTP server, the one of the instance, or none) is chosen when the message is sent (<see cref="IMailRouteResolver"/>).
/// A message without a route is not sent and not dropped: it is parked (<see cref="EmailOutboxMessage.AwaitsMailSetup"/>) and released when the mail is set up.</item>
/// <item>One failing message does not stop the batch, also one that fails before it is sent (while it is read or its route chosen). A failed attempt is tried again after a growing pause; after
/// <see cref="EmailOutboxSettings.MaxAttempts"/> attempts, or at once for a refused recipient or an unusable message, the message is dead.</item>
/// <item>An attempt turned away by the circuit breaker of the organizer's server is only postponed, no attempt is used up.</item>
/// <item>The outcome becomes a delivery event applied in this process (<see cref="IEmailEventProcessor"/>): the status of the e-mail history and the
/// banner of the organizer's own SMTP.</item>
/// <item>What is stored and logged of a failure is its category and the kind of the error (and the codes of an SMTP answer), never the text of a server.</item>
/// </list>
/// </summary>
public class EmailOutboxDispatcher : IEmailOutboxDispatcher
{
    private readonly TabormatDbContext _db;
    private readonly IEmailSender _sender;
    private readonly IMailRouteResolver _routes;
    private readonly IEmailEventProcessor _events;
    private readonly EmailOutboxSettings _settings;
    private readonly TimeProvider _time;
    private readonly ILogger<EmailOutboxDispatcher> _logger;

    // Rows of one bulk e-mail share one attachment set and come one after another: keep the last one loaded.
    private (Guid Id, List<EmailAttachment> Attachments)? _lastSet;

    public EmailOutboxDispatcher(
        TabormatDbContext db,
        IEmailSender sender,
        IMailRouteResolver routes,
        IEmailEventProcessor events,
        IOptions<EmailOutboxSettings> settings,
        TimeProvider time,
        ILogger<EmailOutboxDispatcher> logger)
    {
        _db = db;
        _sender = sender;
        _routes = routes;
        _events = events;
        _settings = settings.Value;
        _time = time;
        _logger = logger;
    }

    private DateTime UtcNow => _time.GetUtcNow().UtcDateTime;

    public async Task<int> DispatchPendingAsync(CancellationToken cancellationToken)
    {
        var handled = 0;
        try
        {
            var now = UtcNow;
            if (!await _db.EmailOutboxMessages.AnyAsync(m => m.DeadAt == null && (m.AwaitsMailSetup || m.NextAttemptAt <= now), cancellationToken))
            {
                return 0; // an empty outbox costs one query per round
            }

            if (!await ReleaseWaitingAsync(cancellationToken))
            {
                // The mail is not set up at all: everything that is due waits, without loading a payload.
                await ParkAllDueAsync(cancellationToken);
            }
            else
            {
                var batch = Math.Max(1, _settings.BatchSize);
                while (handled < batch && await ClaimNextAsync(cancellationToken) is { } claim)
                {
                    await ProcessAsync(claim.Id, claim.Token, cancellationToken);
                    handled++;
                }
            }
        }
        finally
        {
            // Also after a round that was cut short: the sets nobody needs any more are not left lying around.
            if (!cancellationToken.IsCancellationRequested)
            {
                await RemoveUnusedAttachmentSetsAsync(cancellationToken);
            }
        }

        return handled;
    }

    /// <summary>
    /// Lets the parked messages go that have a way out now. False = nothing can be sent at all (the instance has no SMTP server and no organizer has
    /// an own one in use), the due messages are to be parked.
    /// </summary>
    private async Task<bool> ReleaseWaitingAsync(CancellationToken cancellationToken)
    {
        var own = await _routes.OrganizersWithOwnSmtpAsync(cancellationToken);
        var anyRoute = _routes.InstanceConfigured || own.Count > 0;
        if (!anyRoute || !await _db.EmailOutboxMessages.AnyAsync(m => m.AwaitsMailSetup, cancellationToken))
        {
            return anyRoute;
        }

        var now = UtcNow;
        var waiting = _db.EmailOutboxMessages.Where(m => m.AwaitsMailSetup && m.DeadAt == null);
        if (!_routes.InstanceConfigured)
        {
            // An e-mail of an organizer goes out through the own server of that organizer; a system e-mail through the one of the only organizer of the instance.
            var withOwn = own.ToList();
            var systemMail = await _routes.SystemMailOrganizerAsync(cancellationToken) is not null;
            waiting = waiting.Where(m => (m.OrganizerId != null && withOwn.Contains(m.OrganizerId.Value)) || (systemMail && m.OrganizerId == null));
        }

        var released = await waiting.ExecuteUpdateAsync(s => s
            .SetProperty(m => m.AwaitsMailSetup, false)
            .SetProperty(m => m.NextAttemptAt, now), cancellationToken);
        if (released > 0)
        {
            _logger.LogInformation("{Count} e-mails that waited for the mail to be set up are released", released);
        }

        return true;
    }

    private async Task ParkAllDueAsync(CancellationToken cancellationToken)
    {
        var now = UtcNow;
        var parked = await _db.EmailOutboxMessages
            .Where(m => m.DeadAt == null && !m.AwaitsMailSetup && m.NextAttemptAt <= now && (m.LeaseUntil == null || m.LeaseUntil <= now))
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.AwaitsMailSetup, true), cancellationToken);
        if (parked > 0)
        {
            _logger.LogWarning("{Count} e-mails wait: no SMTP server is set up (Smtp__Host, or an own SMTP server of an organizer)", parked);
        }
    }

    /// <summary>
    /// Takes the next due message and gives it a lease, in one short transaction: the row lock (PostgreSQL <c>FOR UPDATE SKIP LOCKED</c>, so another
    /// dispatcher skips what this one is claiming) ends with the transaction, before the message is sent. A message whose lease ran out was being handled (read, sent) by a
    /// dispatcher that died: the claim counts that as a failed attempt, so a message that kills the process every time does not circle forever.
    /// </summary>
    private async Task<(Guid Id, Guid Token)?> ClaimNextAsync(CancellationToken cancellationToken)
    {
        var now = UtcNow;
        var token = Guid.NewGuid();
        var leaseUntil = now.AddSeconds(Math.Max(1, _settings.LeaseSeconds));

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        var ids = await _db.Database.SqlQuery<Guid>($"""
            SELECT "Id" AS "Value" FROM "EmailOutboxMessages"
            WHERE "DeadAt" IS NULL AND NOT "AwaitsMailSetup" AND "NextAttemptAt" <= {now}
              AND ("LeaseUntil" IS NULL OR "LeaseUntil" <= {now})
            ORDER BY "Priority" DESC, "CreatedAt"
            LIMIT 1
            FOR UPDATE SKIP LOCKED
            """).ToListAsync(cancellationToken);
        if (ids.Count == 0)
        {
            await transaction.CommitAsync(CancellationToken.None);
            return null;
        }

        var id = ids[0];
        await _db.EmailOutboxMessages.Where(m => m.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(m => m.AttemptCount, m => m.LeaseToken != null ? m.AttemptCount + 1 : m.AttemptCount)
            .SetProperty(m => m.LeaseUntil, (DateTime?)leaseUntil)
            .SetProperty(m => m.LeaseToken, (Guid?)token), cancellationToken);
        // Not the caller's token: once the claim is written it is committed, and the message is handled or its lease released.
        await transaction.CommitAsync(CancellationToken.None);
        return (id, token);
    }

    private async Task ProcessAsync(Guid id, Guid token, CancellationToken cancellationToken)
    {
        // The row is claimed: until the message is handed to the sender, whatever ends this without an outcome written is dealt with here, and one message
        // never ends the batch. The API stopping lets the lease go (the message is not lost, no attempt is used up, the next round takes it instead of waiting
        // for the lease to run out, which would count as a dispatcher that died). Any other exception (a failing read, an unreadable route) is a failed attempt
        // of this message like a failed send: it is counted, tried again after a growing pause, and dead after the attempts, while the batch goes on with the
        // next message. A message the sender accepted keeps its lease: if what follows fails, it is sent again after the lease, not at once and again and again.
        var handedOver = false;
        try
        {
            // Not tracked: a message is loaded (and released) one at a time, as a payload can come with megabytes of attachments.
            var row = await _db.EmailOutboxMessages.AsNoTracking().SingleOrDefaultAsync(m => m.Id == id && m.LeaseToken == token, cancellationToken);
            if (row is null)
            {
                return; // taken over after the lease ran out, or removed meanwhile
            }

            // Before the message is read: one that took the process down while it was read (or sent) every time must not be read once more.
            var maxAttempts = Math.Max(1, _settings.MaxAttempts);
            if (row.AttemptCount >= maxAttempts)
            {
                // The attempts are used up by the claims of dispatchers that died while handling it.
                await GiveUpAsync(row, token, row.AttemptCount, "The dispatcher died while handling this message too many times.", route: null, EmailEventCategories.RetriesExhausted);
                _logger.LogError("Email outbox message {MessageId} given up after {Attempt} claims that did not end", row.MessageId, row.AttemptCount);
                return;
            }

            var (message, unreadable) = await ReadMessageAsync(row, cancellationToken);
            if (message is null)
            {
                // The message itself is broken: no retry can help, and the other messages are not its business.
                await GiveUpAsync(row, token, row.AttemptCount, unreadable!, route: null, EmailEventCategories.InvalidMessage);
                _logger.LogError("Email outbox message {MessageId} cannot be read and will not be sent: {Error}", row.MessageId, unreadable);
                return;
            }

            var route = await _routes.ResolveAsync(row.OrganizerId, cancellationToken);
            if (route is null)
            {
                await ParkAsync(id, token);
                return;
            }

            message.Transport = route.Value.Transport;
            EmailSendResult result;
            try
            {
                using var sendLimit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                sendLimit.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _settings.SendTimeoutSeconds)));
                result = await _sender.SendAsync(message, sendLimit.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                // (The API stopping is not a failure of the message: whether the server took it is unknown, so it stays, and the lease is let go below.)
                await FailAsync(row, token, message, route.Value, ex);
                return;
            }

            handedOver = true;

            // Delete right away: the payload holds personal data and attachments. If this delete fails the message is sent again after the lease.
            await _db.EmailOutboxMessages.Where(m => m.Id == id).ExecuteDeleteAsync(CancellationToken.None);
            _logger.LogInformation("Email outbox message {MessageId} sent through {Route}", row.MessageId, result.Route);
            await ApplyEventAsync(NewEvent(message, DeliveredStatusOf(result.Route), category: null, route.Value, result.ProviderMessageId));
        }
        catch (Exception ex) when (!handedOver && ex is OperationCanceledException && cancellationToken.IsCancellationRequested)
        {
            await ReleaseLeaseOfAnInterruptedRunAsync(id, token);
            throw;
        }
        catch (Exception ex) when (!handedOver)
        {
            try
            {
                await FailBeforeTheSendAsync(id, token, ex);
            }
            catch (Exception)
            {
                // Not even the failure can be written (the database is gone): the round ends with the original exception, the lease runs out by itself.
                await ReleaseLeaseOfAnInterruptedRunAsync(id, token);
                ExceptionDispatchInfo.Capture(ex).Throw();
            }
        }
    }

    /// <summary>
    /// An exception while the claimed message was loaded, read or its route chosen, so before the sender had it: counted as a failed attempt, the next one
    /// after a growing pause, the message dead when the attempts are used up. What is stored and logged is the category and the kind of the exception,
    /// never its text (it can quote the payload).
    /// </summary>
    private async Task FailBeforeTheSendAsync(Guid id, Guid token, Exception failure)
    {
        var current = await _db.EmailOutboxMessages.AsNoTracking().Where(m => m.Id == id && m.LeaseToken == token)
            .Select(m => new { m.MessageId, m.AttemptCount }).SingleOrDefaultAsync(CancellationToken.None);
        if (current is null)
        {
            return; // taken over after the lease ran out, or removed meanwhile
        }

        var (category, kind) = EmailSendFailures.Classify(failure);
        var lastError = Truncate($"{category}: {kind}")!;
        var attempts = current.AttemptCount + 1;
        if (attempts >= Math.Max(1, _settings.MaxAttempts))
        {
            await GiveUpAsync(new EmailOutboxMessage { Id = id, MessageId = current.MessageId }, token, attempts, lastError, route: null, EmailEventCategories.RetriesExhausted);
            _logger.LogError("Email outbox message {MessageId} failed for good after {Attempt} attempts before it could be sent: {Error}", current.MessageId, attempts, lastError);
            return;
        }

        var nextAttemptAt = UtcNow + GetRetryDelay(attempts);
        await ScheduleAsync(id, token, attempts, lastError, nextAttemptAt);
        _logger.LogWarning("Email outbox message {MessageId} could not be handled (attempt {Attempt}), next attempt at {NextAttemptAt}: {Error}",
            current.MessageId, attempts, nextAttemptAt, lastError);
    }

    /// <summary>The message of the row with its attachments, or the reason it cannot be read.</summary>
    private async Task<(EmailMessage? Message, string? Unreadable)> ReadMessageAsync(EmailOutboxMessage row, CancellationToken cancellationToken)
    {
        try
        {
            var message = JsonSerializer.Deserialize<EmailMessage>(row.Payload);
            if (message is null)
            {
                return (null, "Empty outbox payload.");
            }

            if (row.AttachmentSetId is Guid setId)
            {
                if (_lastSet?.Id != setId)
                {
                    var setPayload = await _db.EmailOutboxAttachmentSets
                        .Where(s => s.Id == setId)
                        .Select(s => s.Payload)
                        .SingleOrDefaultAsync(cancellationToken);
                    var attachments = setPayload is null ? null : JsonSerializer.Deserialize<List<EmailAttachment>>(setPayload);
                    _lastSet = attachments is null ? null : (setId, attachments);
                }

                if (_lastSet is null)
                {
                    return (null, "The message's attachment set is missing.");
                }

                message.Attachments = _lastSet.Value.Attachments;
            }

            return (message, null);
        }
        catch (JsonException)
        {
            // The text of the exception quotes the payload, which is personal data.
            return (null, "The outbox payload cannot be read.");
        }
    }

    private async Task FailAsync(EmailOutboxMessage row, Guid token, EmailMessage message, MailRoute route, Exception failure)
    {
        var (category, detail) = EmailSendFailures.Classify(failure);
        var lastError = Truncate($"{category}: {detail}")!;
        var now = UtcNow;

        if (failure is EmailSendException { RetryAfter: { } wait })
        {
            // Turned away by the circuit breaker of the organizer's server, which is open because of an earlier failure: not an attempt of this message.
            var next = now + (wait < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : wait);
            await ScheduleAsync(row.Id, token, row.AttemptCount, lastError, next);
            _logger.LogInformation("Email outbox message {MessageId} waits for the server of the organizer until {NextAttemptAt}: {Category}", row.MessageId, next, category);
            return;
        }

        var permanent = EmailSendFailures.IsPermanent(failure);
        var attempts = row.AttemptCount + 1;
        if (permanent || attempts >= Math.Max(1, _settings.MaxAttempts))
        {
            // For an e-mail of the organizer's own server the cause of the failure stays the category of the event: it raises the banner of that server.
            var finalCategory = permanent
                ? EmailSendFailures.FinalCategory(failure, permanent)
                : route.Kind == EmailRoute.OwnSmtp ? category : EmailEventCategories.RetriesExhausted;
            await GiveUpAsync(row, token, attempts, lastError, route, finalCategory);
            _logger.LogError("Email outbox message {MessageId} failed for good after {Attempt} attempts: {Error}", row.MessageId, attempts, lastError);
            return;
        }

        var nextAttemptAt = now + GetRetryDelay(attempts);
        await ScheduleAsync(row.Id, token, attempts, lastError, nextAttemptAt);
        _logger.LogWarning("Email outbox message {MessageId} not sent (attempt {Attempt}), next attempt at {NextAttemptAt}: {Error}",
            row.MessageId, attempts, nextAttemptAt, lastError);
        if (route.Kind == EmailRoute.OwnSmtp)
        {
            await ApplyEventAsync(NewEvent(message, EmailEventStatus.AttemptFailed, category, route, providerMessageId: null));
        }
    }

    private async Task ScheduleAsync(Guid id, Guid token, int attempts, string lastError, DateTime nextAttemptAt) =>
        await _db.EmailOutboxMessages.Where(m => m.Id == id && m.LeaseToken == token).ExecuteUpdateAsync(s => s
            .SetProperty(m => m.AttemptCount, attempts)
            .SetProperty(m => m.LastError, lastError)
            .SetProperty(m => m.NextAttemptAt, nextAttemptAt)
            .SetProperty(m => m.LeaseUntil, (DateTime?)null)
            .SetProperty(m => m.LeaseToken, (Guid?)null), CancellationToken.None);

    private async Task GiveUpAsync(EmailOutboxMessage row, Guid token, int attempts, string lastError, MailRoute? route, string category)
    {
        var now = UtcNow;
        var error = Truncate(lastError);
        await _db.EmailOutboxMessages.Where(m => m.Id == row.Id && m.LeaseToken == token).ExecuteUpdateAsync(s => s
            .SetProperty(m => m.AttemptCount, attempts)
            .SetProperty(m => m.LastError, error)
            .SetProperty(m => m.DeadAt, (DateTime?)now)
            .SetProperty(m => m.LeaseUntil, (DateTime?)null)
            .SetProperty(m => m.LeaseToken, (Guid?)null), CancellationToken.None);

        var ownRoute = route is { Kind: EmailRoute.OwnSmtp } r ? r : (MailRoute?)null;
        await ApplyEventAsync(new EmailEvent
        {
            MessageId = row.MessageId,
            CorrelationId = row.MessageId,
            Status = EmailEventStatus.Failed,
            Category = category,
            OccurredAt = _time.GetUtcNow(),
            OrganizerId = ownRoute?.OrganizerId
        });
    }

    private Task ParkAsync(Guid id, Guid token) =>
        _db.EmailOutboxMessages.Where(m => m.Id == id && m.LeaseToken == token).ExecuteUpdateAsync(s => s
            .SetProperty(m => m.AwaitsMailSetup, true)
            .SetProperty(m => m.LeaseUntil, (DateTime?)null)
            .SetProperty(m => m.LeaseToken, (Guid?)null), CancellationToken.None);

    /// <summary>Lets the lease go after the processing was cut short, so that the original exception is the one that goes on: a lease that cannot be released runs out by itself.</summary>
    private async Task ReleaseLeaseOfAnInterruptedRunAsync(Guid id, Guid token)
    {
        try
        {
            await _db.EmailOutboxMessages.Where(m => m.Id == id && m.LeaseToken == token).ExecuteUpdateAsync(s => s
                .SetProperty(m => m.LeaseUntil, (DateTime?)null)
                .SetProperty(m => m.LeaseToken, (Guid?)null), CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "The lease of email outbox row {RowId} could not be let go, it runs out by itself", id);
        }
    }

    /// <summary>What a message the sender took became: sent through the server of the instance or of the organizer, or kept by the public demo.</summary>
    internal static EmailEventStatus DeliveredStatusOf(EmailRoute route) => route switch
    {
        EmailRoute.OwnSmtp => EmailEventStatus.SentViaOwnSmtp,
        EmailRoute.Demo => EmailEventStatus.CapturedInDemo,
        _ => EmailEventStatus.Sent
    };

    private EmailEvent NewEvent(EmailMessage message, EmailEventStatus status, string? category, MailRoute route, string? providerMessageId) => new()
    {
        MessageId = message.MessageId,
        CorrelationId = message.MessageId,
        Status = status,
        Category = category,
        ProviderMessageId = providerMessageId,
        OccurredAt = _time.GetUtcNow(),
        // Only an e-mail that went (or was to go) through an own server says something about that server.
        OrganizerId = route.Kind == EmailRoute.OwnSmtp ? route.OrganizerId : null
    };

    // What became of an e-mail is best effort: the e-mail is sent (or has failed) whether or not its status could be written.
    private async Task ApplyEventAsync(EmailEvent emailEvent)
    {
        try
        {
            await _events.ProcessAsync(emailEvent, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "The delivery status of email {MessageId} could not be recorded", emailEvent.MessageId);
        }
    }

    /// <summary>
    /// Smaže sady příloh, které už žádná zpráva nepotřebuje. Jen starší než
    /// <see cref="EmailOutboxSettings.AttachmentSetGraceMinutes"/>: hromadný e-mail může do sady ještě přidávat zprávy.
    /// </summary>
    private async Task RemoveUnusedAttachmentSetsAsync(CancellationToken cancellationToken)
    {
        var cutoff = UtcNow.AddMinutes(-Math.Max(1, _settings.AttachmentSetGraceMinutes));
        var unusedIds = await _db.EmailOutboxAttachmentSets
            .Where(s => s.CreatedAt < cutoff && !_db.EmailOutboxMessages.Any(m => m.AttachmentSetId == s.Id))
            .Select(s => s.Id)
            .Take(100)
            .ToListAsync(cancellationToken);
        if (unusedIds.Count == 0)
            return;

        foreach (var setId in unusedIds)
        {
            _db.EmailOutboxAttachmentSets.Remove(new EmailOutboxAttachmentSet { Id = setId });
        }

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex)
        {
            // A message referenced a set meanwhile (the foreign key restricts the delete); try again next round.
            _logger.LogWarning(ex, "Unused email outbox attachment sets could not be removed.");
            _db.ChangeTracker.Clear();
        }
    }

    private static string? Truncate(string? error) => error is { Length: > 1000 } ? error[..1000] : error;

    internal TimeSpan GetRetryDelay(int attemptCount)
    {
        var seconds = Math.Pow(2, Math.Min(attemptCount, 20));
        return TimeSpan.FromSeconds(Math.Min(seconds, Math.Max(1, _settings.MaxRetryDelaySeconds)));
    }
}
