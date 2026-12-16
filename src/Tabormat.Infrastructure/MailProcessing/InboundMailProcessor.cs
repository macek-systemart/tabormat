using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.Data.Configurations;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.MailProcessing;

public interface IInboundMailProcessor
{
    /// <summary>Takes the due messages of the queue (at most <c>BatchSize</c>) and processes them; returns how many it took.</summary>
    Task<int> ProcessPendingAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Turns the stored inbound messages (<see cref="InboundMessage"/>) into e-mails of the mailbox (<see cref="InboundEmail"/>), E2c, D-096.
/// <list type="bullet">
/// <item>A message is taken in a short transaction with <c>FOR UPDATE SKIP LOCKED</c> (two API instances run side by side during a
/// deploy), one at a time, and marked <see cref="InboundMessageStatus.Processing"/>, and the attempt is counted at once: a message that
/// kills the process every time ends as <see cref="InboundMessageStatus.Failed"/> instead of looping through restarts, and takes no
/// other message with it.</item>
/// <item>What is done with the message afterwards is written only while the row still carries the attempt it was taken with, so a
/// slow instance cannot overwrite what the one that took the message over has done.</item>
/// <item>A message left in <see cref="InboundMessageStatus.Processing"/> longer than <c>StuckAfterMinutes</c> is taken again (time based,
/// not a reset at start: the other instance may be working on it).</item>
/// <item>A failure that no retry would change (not a message, a limit) ends the message as failed; any other (the database, the disk, a raw
/// file that is not there: the volume may be back) is retried after <c>RetryDelaySeconds</c> until <c>MaxAttempts</c>. The row keeps only
/// the category of the failure, and the log never has the subject, the body or an address of a message.</item>
/// </list>
/// </summary>
public sealed class InboundMailProcessor : IInboundMailProcessor
{
    // The download never takes more (MailboxPollingSettings.MaxMessageSizeMBLimit); a bigger file is not a message of ours.
    private const long MaxRawBytes = MailboxPollingSettings.MaxMessageSizeMBLimit * 1024L * 1024L;

    private const int ErrorMaxLength = 200;
    private static readonly TimeSpan ReleaseTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan NotifyTimeout = TimeSpan.FromSeconds(10);

    private readonly IServiceScopeFactory _scopes;
    private readonly MailProcessingSettings _settings;
    private readonly TimeProvider _time;
    private readonly ILogger<InboundMailProcessor> _logger;

    public InboundMailProcessor(
        IServiceScopeFactory scopes,
        IOptions<MailProcessingSettings> settings,
        TimeProvider time,
        ILogger<InboundMailProcessor> logger)
    {
        _scopes = scopes;
        _settings = settings.Value;
        _time = time;
        _logger = logger;
    }

    private sealed record Claimed(
        Guid Id, int Attempt, long Size, string RawPath, DateTime ReceivedAt, InboundDelivery Delivery);

    public async Task<int> ProcessPendingAsync(CancellationToken cancellationToken = default)
    {
        var taken = 0;
        while (taken < _settings.BatchSize)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var (found, claimed) = await ClaimOneAsync(cancellationToken);
            if (!found)
            {
                break;
            }

            taken++;
            if (claimed is null)
            {
                continue; // given up at the claim
            }

            try
            {
                await ProcessOneAsync(claimed, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The host is stopping: the message goes back to the queue without losing the attempt.
                await ReleaseAsync(claimed);
                throw;
            }
        }

        return taken;
    }

    // One message at a time: a batch claimed up front would count an attempt for every message in it, so a message that kills the
    // process would take the whole batch with it to Failed. Found is false when nothing is due; Claimed is null when what was found
    // was given up (no attempts left).
    private async Task<(bool Found, Claimed? Claimed)> ClaimOneAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();

        var now = _time.GetUtcNow().UtcDateTime;
        var stuckBefore = now.AddMinutes(-_settings.StuckAfterMinutes);
        var retryBefore = now.AddSeconds(-_settings.RetryDelaySeconds);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var rows = await db.InboundMessages
            .FromSql($"""
                SELECT * FROM "InboundMessages"
                WHERE ("Status" = 'Received' AND ("LastAttemptAt" IS NULL OR "LastAttemptAt" <= {retryBefore}))
                   OR ("Status" = 'Processing' AND ("LastAttemptAt" IS NULL OR "LastAttemptAt" <= {stuckBefore}))
                ORDER BY "ReceivedAt"
                LIMIT 1
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);

        var row = rows.SingleOrDefault();
        if (row is null)
        {
            return (false, null);
        }

        Claimed? claimed = null;
        if (row.Attempts >= _settings.MaxAttempts)
        {
            // Taken the last time and never finished: the process dies with it, or it is stuck every time.
            row.Status = InboundMessageStatus.Failed;
            row.LastError = InboundMailFailure.AttemptsExhausted;
            row.ProcessedAt = now;
            _logger.LogError("Inbound mail {MessageId} failed for good: {Category} after {Attempts} attempts", row.Id, row.LastError, row.Attempts);
        }
        else
        {
            row.Status = InboundMessageStatus.Processing;
            row.Attempts++;
            row.LastAttemptAt = now;
            claimed = new Claimed(
                row.Id,
                row.Attempts,
                row.Size,
                row.RawPath,
                row.ReceivedAt,
                new InboundDelivery(row.OrganizerId, row.Source));
        }

        await db.SaveChangesAsync(cancellationToken);

        // Not the caller's token: once the row is marked it must stay marked.
        await transaction.CommitAsync(CancellationToken.None);
        return (true, claimed);
    }

    private async Task ProcessOneAsync(Claimed claimed, CancellationToken cancellationToken)
    {
        try
        {
            await HandleAsync(claimed, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (InboundMailRejectedException ex)
        {
            await SettleAsync(claimed, InboundMessageStatus.Failed, ex.Category);
            _logger.LogWarning("Inbound mail {MessageId} failed for good: {Category}", claimed.Id, ex.Category);
        }
        catch (RawFileMissingException)
        {
            // The file may be back (a volume that was not mounted yet): tried again like any other failure, and failed after the last try.
            await RetryOrFailAsync(claimed, InboundMailFailure.RawMissing);
        }
        catch (Exception ex)
        {
            // The text of an exception can quote the message (a header, a key of the database), so only its type is kept.
            await RetryOrFailAsync(claimed, $"{InboundMailFailure.Unexpected}:{ex.GetType().Name}");
        }
    }

    private async Task RetryOrFailAsync(Claimed claimed, string category)
    {
        var failed = claimed.Attempt >= _settings.MaxAttempts;
        await SettleAsync(claimed, failed ? InboundMessageStatus.Failed : InboundMessageStatus.Received, category);
        _logger.Log(
            failed ? LogLevel.Error : LogLevel.Warning,
            "Inbound mail {MessageId} not processed (attempt {Attempt} of {MaxAttempts}): {Category}{Outcome}",
            claimed.Id, claimed.Attempt, _settings.MaxAttempts, category, failed ? ", given up" : ", will be tried again");
    }

    private sealed class RawFileMissingException : Exception
    {
    }

    private async Task HandleAsync(Claimed claimed, CancellationToken cancellationToken)
    {
        using var scope = _scopes.CreateScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<TabormatDbContext>();
        var analyzer = services.GetRequiredService<InboundMailAnalyzer>();

        var storage = services.GetRequiredService<IFileStorageService>();

        if (claimed.Size > MaxRawBytes)
        {
            throw new InboundMailRejectedException(InboundMailFailure.TooLarge);
        }

        var (raw, _, _) = await storage.GetFileAsync(claimed.RawPath, cancellationToken);
        if (raw is null)
        {
            throw new RawFileMissingException();
        }

        var ownSenderAddress = await db.OrganizerMailSettings.AsNoTracking()
            .Where(s => s.OrganizerId == claimed.Delivery.OrganizerId)
            .Select(s => s.OwnFromEmail)
            .FirstOrDefaultAsync(cancellationToken);
        var analysis = analyzer.Analyze(raw, ownSenderAddress, cancellationToken);
        var mail = analysis.Mail;

        if (analysis.Verdict.Drop)
        {
            await FinishWithoutEmailAsync(db, storage, claimed, InboundMessageStatus.Dropped, analysis.Verdict.DropReason, cancellationToken);
            return;
        }

        // Identical bytes are a message the mailbox has already, whatever its Message-ID says, and not worth a DNS query.
        if (await HasSameBytesAsync(db, claimed.Delivery.OrganizerId, analysis.RawSha256, cancellationToken))
        {
            await FinishWithoutEmailAsync(db, storage, claimed, InboundMessageStatus.Duplicate, null, cancellationToken);
            return;
        }

        // The parsed message is not read after this: see InboundMailAnalyzer.VerifyAsync (D-094).
        var verification = await analyzer.VerifyAsync(analysis, cancellationToken);
        var routing = await analyzer.RouteAsync(analysis, claimed.Delivery, cancellationToken);

        var stored = await PlaceAsync(db, storage, services.GetRequiredService<MailThreadResolver>(), claimed, analysis, verification, routing, cancellationToken);
        if (stored is not null)
        {
            await NotifyAsync(services, stored);
        }
    }

    // The organizer hears about new mail (E3a, D-098) only after the e-mail is committed, and whatever the notification does never takes the
    // message back or fails its processing: a message that is in the mailbox is processed, with or without the courtesy. Its own time limit,
    // not the token of the host: a stopping host must not leave a claimed interval without the e-mail it stands for.
    private async Task NotifyAsync(IServiceProvider services, InboundEmail email)
    {
        using var timeout = new CancellationTokenSource(NotifyTimeout);
        try
        {
            var outcome = await services.GetRequiredService<IInboxNotificationService>().NotifyNewMailAsync(email, timeout.Token);
            _logger.LogInformation("Inbound mail {MessageId}: notification of the organizer {Outcome}", email.InboundMessageId, outcome);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("The notification of the organizer about inbound mail {MessageId} failed ({ExceptionType})", email.InboundMessageId, ex.GetType().Name);
        }
    }

    // What the mailbox does with the message (D-096): a duplicate is settled, anything else is stored. A message that carries the
    // Message-ID of another message of the mailbox is stored without it (the unique index lets only one e-mail have it). The unique
    // indexes also settle the race of two copies processed at the same time: the one that loses it looks again, and by then the other
    // copy is in the mailbox. Returns the e-mail this call stored; null when it stored none (a duplicate, or taken over by another processor).
    private async Task<InboundEmail?> PlaceAsync(
        TabormatDbContext db, IFileStorageService storage, MailThreadResolver threads, Claimed claimed, InboundMailAnalysis analysis,
        InboundSenderVerification verification, InboundRouting routing, CancellationToken cancellationToken)
    {
        var organizerId = claimed.Delivery.OrganizerId;
        for (var round = 0; round < MaxPlacementRounds; round++)
        {
            var placement = await HasSameBytesAsync(db, organizerId, analysis.RawSha256, cancellationToken)
                ? Placement.Duplicate
                : await PlacementOfAsync(db, organizerId, analysis.Mail, analysis.RawSha256, verification.Status, cancellationToken);
            if (placement == Placement.Duplicate)
            {
                await FinishWithoutEmailAsync(db, storage, claimed, InboundMessageStatus.Duplicate, null, cancellationToken);
                return null;
            }

            var withoutMessageId = placement is Placement.OtherSender or Placement.Unproven;
            var email = BuildEmail(claimed, analysis, verification, routing, withoutMessageId);
            email.ThreadKey = await threads.ResolveAsync(email, cancellationToken);
            switch (await SaveProcessedAsync(db, claimed, email, withoutMessageId ? InboundMailFailure.MessageIdConflict : null, cancellationToken))
            {
                case SaveResult.Saved:
                    _logger.LogInformation(
                        "Inbound mail {MessageId} processed as {EmailId}: {AttachmentCount} attachments, camp {HasCamp}, application {Source}, sender {Verification}, automatic {IsAutomatic}",
                        claimed.Id, email.Id, email.Attachments.Count, email.CampId is not null, email.AssignmentSource, email.SenderVerification, email.IsAutomatic);
                    if (withoutMessageId)
                    {
                        _logger.LogWarning(
                            "Inbound mail {MessageId} has the Message-ID of another message of the mailbox ({Reason}), stored without it", claimed.Id, placement);
                    }

                    return email;
                case SaveResult.TakenOver:
                    _logger.LogWarning("Inbound mail {MessageId} was taken over by another processor, its result is dropped", claimed.Id);
                    return null;
                case SaveResult.SameBytes:
                    db.ChangeTracker.Clear();
                    await FinishWithoutEmailAsync(db, storage, claimed, InboundMessageStatus.Duplicate, null, cancellationToken);
                    return null;
                case SaveResult.MessageIdTaken:
                    db.ChangeTracker.Clear();
                    break;
            }
        }

        throw new InvalidOperationException("The Message-ID of an inbound mail kept being taken while it was stored.");
    }

    private const int MaxPlacementRounds = 3;

    private enum Placement
    {
        /// <summary>No e-mail of the mailbox has its Message-ID (or it has none): stored as it is.</summary>
        Free,

        /// <summary>The same message as one the mailbox has (the same Message-ID from the same sender, both copies Verified).</summary>
        Duplicate,

        /// <summary>Another sender's message has this Message-ID: stored as another message, without the identifier.</summary>
        OtherSender,

        /// <summary>The same sender's message has it, but the two copies are not both Verified (the From of one may be forged): stored without the identifier.</summary>
        Unproven,
    }

    private static Task<bool> HasSameBytesAsync(TabormatDbContext db, Guid organizerId, string rawSha256, CancellationToken cancellationToken) =>
        db.InboundEmails.AnyAsync(e => e.OrganizerId == organizerId && e.RawSha256 == rawSha256, cancellationToken);

    // The Message-ID is unique in the mailbox (the index of InboundEmails), so there is at most one holder of it. A holder with the same bytes is the same message, whatever the
    // verdicts say: the copy that got there between the check for the same bytes and this lookup is the one the check would have found, and the hash index does not cover
    // an e-mail that has a Message-ID, so nothing else would stop the second copy from being stored without it.
    private static async Task<Placement> PlacementOfAsync(
        TabormatDbContext db, Guid organizerId, ParsedInboundMail mail, string rawSha256, SenderVerificationStatus verification, CancellationToken cancellationToken)
    {
        if (mail.MessageId is null)
        {
            return Placement.Free;
        }

        var holder = await db.InboundEmails
            .AsNoTracking()
            .Where(e => e.OrganizerId == organizerId && e.MessageIdHeader == mail.MessageId)
            .Select(e => new { e.FromAddress, e.SenderVerification, e.RawSha256 })
            .SingleOrDefaultAsync(cancellationToken);
        if (holder is null)
        {
            return Placement.Free;
        }

        if (holder.RawSha256 == rawSha256)
        {
            return Placement.Duplicate;
        }

        if (!InboundMailDedup.SameSender(holder.FromAddress, mail.FromAddress))
        {
            return Placement.OtherSender;
        }

        return InboundMailDedup.IsProvenSameMessage(verification, holder.SenderVerification) ? Placement.Duplicate : Placement.Unproven;
    }

    private static InboundEmail BuildEmail(
        Claimed claimed, InboundMailAnalysis analysis, InboundSenderVerification verification, InboundRouting routing, bool withoutMessageId)
    {
        var mail = analysis.Mail;
        return new InboundEmail
        {
            Id = Guid.NewGuid(),
            OrganizerId = claimed.Delivery.OrganizerId,
            CampId = routing.CampId,
            ApplicationId = routing.ApplicationId,
            AssignmentSource = routing.Source,
            Source = claimed.Delivery.Source,
            InboundMessageId = claimed.Id,
            MessageIdHeader = withoutMessageId ? null : mail.MessageId,
            InReplyTo = mail.InReplyTo,
            References = mail.References,
            FromAddress = mail.FromAddress,
            FromName = mail.FromName,
            To = mail.To,
            Cc = mail.Cc,
            ReplyTo = mail.ReplyTo,
            Subject = mail.Subject,
            Preview = InboundPreview.Of(mail.TextBody),
            TextBody = mail.TextBody,
            HtmlBody = mail.HtmlBody,
            SentDate = mail.SentDate,
            ReceivedAt = claimed.ReceivedAt,
            IsAutomatic = analysis.Verdict.IsAutomatic,
            RawPath = claimed.RawPath,
            Size = claimed.Size,
            RawSha256 = analysis.RawSha256,
            SenderVerification = verification.Status,
            SenderVerificationDetail = verification.Detail,
            Attachments = mail.Attachments
                .Select(attachment => new InboundEmailAttachment
                {
                    Id = Guid.NewGuid(),
                    FileName = attachment.FileName,
                    ContentType = attachment.ContentType,
                    Size = attachment.Size,
                    PartIndex = attachment.PartIndex,
                    ContentId = attachment.ContentId,
                    IsInline = attachment.IsInline,
                })
                .ToList(),
        };
    }

    private enum SaveResult
    {
        Saved,

        /// <summary>The unique index of the Message-ID refused the e-mail: another copy of the message got there first.</summary>
        MessageIdTaken,

        /// <summary>The unique index of the hash refused the e-mail: the same bytes are in the mailbox (without a Message-ID).</summary>
        SameBytes,

        TakenOver,
    }

    // The message turns into its e-mail in one transaction: the row of the queue is marked processed first (that takes its lock and
    // tells whether this attempt still owns the message), then the e-mail is inserted. A unique index that refuses the e-mail is the
    // same message arriving at the same time; the transaction is rolled back and the caller looks at the mailbox again.
    private async Task<SaveResult> SaveProcessedAsync(
        TabormatDbContext db, Claimed claimed, InboundEmail email, string? note, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await SetOutcomeAsync(db, claimed, InboundMessageStatus.Processed, note, cancellationToken))
        {
            return SaveResult.TakenOver;
        }

        db.InboundEmails.Add(email);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ViolatedIndex(ex) is InboundEmailConfiguration.MessageIdIndexName)
        {
            return SaveResult.MessageIdTaken;
        }
        catch (DbUpdateException ex) when (ViolatedIndex(ex) is InboundEmailConfiguration.RawHashIndexName)
        {
            return SaveResult.SameBytes;
        }

        await transaction.CommitAsync(CancellationToken.None);
        return SaveResult.Saved;
    }

    private static string? ViolatedIndex(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } violation ? violation.ConstraintName : null;

    // A message that gets no e-mail (a duplicate, a loop): the status is written first (with the reason of a drop in LastError), then
    // its raw file is deleted unless an e-mail of the mailbox still points to it. A crash between the two leaves a file nobody needs,
    // never a row without its file.
    private async Task FinishWithoutEmailAsync(
        TabormatDbContext db, IFileStorageService storage, Claimed claimed, InboundMessageStatus status, string? reason, CancellationToken cancellationToken)
    {
        if (!await SetOutcomeAsync(db, claimed, status, reason, cancellationToken))
        {
            _logger.LogWarning("Inbound mail {MessageId} was taken over by another processor, its result is dropped", claimed.Id);
            return;
        }

        _logger.LogInformation("Inbound mail {MessageId} {Status}{Reason}", claimed.Id, status, reason is null ? string.Empty : $": {reason}");

        // Not the token of the caller: once the status is written the file has to go, or a stopping host leaves it behind for good.
        if (await db.InboundEmails.AnyAsync(e => e.RawPath == claimed.RawPath, CancellationToken.None))
        {
            return;
        }

        try
        {
            await storage.DeleteFileAsync(claimed.RawPath, CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning("The raw file of inbound mail {MessageId} could not be deleted ({ExceptionType})", claimed.Id, ex.GetType().Name);
        }
    }

    // Writes the outcome of an attempt, and only while the row still carries the attempt; false when another processor took the message over.
    private async Task<bool> SetOutcomeAsync(
        TabormatDbContext db, Claimed claimed, InboundMessageStatus status, string? error, CancellationToken cancellationToken)
    {
        var processedAt = status is InboundMessageStatus.Received ? (DateTime?)null : _time.GetUtcNow().UtcDateTime;
        var updated = await db.InboundMessages
            .Where(m => m.Id == claimed.Id && m.Status == InboundMessageStatus.Processing && m.Attempts == claimed.Attempt)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(m => m.Status, status)
                    .SetProperty(m => m.LastError, error)
                    .SetProperty(m => m.ProcessedAt, processedAt),
                cancellationToken);
        return updated == 1;
    }

    // The failure paths: a fresh context (the one of the attempt may be in any state), and no token of the caller (a stopping host
    // must still write down what happened). When even this fails the row stays in Processing and is taken again as stuck.
    private async Task SettleAsync(Claimed claimed, InboundMessageStatus status, string error)
    {
        try
        {
            using var timeout = new CancellationTokenSource(ReleaseTimeout);
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
            await SetOutcomeAsync(db, claimed, status, Truncate(error), timeout.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError("The outcome of inbound mail {MessageId} could not be written ({ExceptionType}); it is taken again as stuck", claimed.Id, ex.GetType().Name);
        }
    }

    private async Task ReleaseAsync(Claimed claimed)
    {
        try
        {
            using var timeout = new CancellationTokenSource(ReleaseTimeout);
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
            await db.InboundMessages
                .Where(m => m.Id == claimed.Id && m.Status == InboundMessageStatus.Processing && m.Attempts == claimed.Attempt)
                .ExecuteUpdateAsync(
                    set => set
                        .SetProperty(m => m.Status, InboundMessageStatus.Received)
                        .SetProperty(m => m.Attempts, m => m.Attempts - 1)
                        .SetProperty(m => m.LastAttemptAt, (DateTime?)null),
                    timeout.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning("Inbound mail {MessageId} could not be given back to the queue ({ExceptionType}); it is taken again as stuck", claimed.Id, ex.GetType().Name);
        }
    }

    private static string Truncate(string value) => value.Length <= ErrorMaxLength ? value : value[..ErrorMaxLength];
}
