using System.Buffers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Tabormat.Application.Models;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.MailProcessing;
using Tabormat.Shared;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.MailboxPolling;

/// <summary>
/// The database side of the download of the organizers' own mailboxes (E5, D-100). Which mailbox is due and who holds it is decided by conditional
/// updates (no lock outlives a statement), so several API instances share the work without a coordinator. Every write of a round is conditional on the
/// <see cref="MailboxPollJob.LeaseUntil"/> the round claimed: when the mailbox was changed, deleted or taken over meanwhile, the write finds nothing and
/// <see cref="MailboxRoundSupersededException"/> stops the round. A message is stored with the move of its cursor in one transaction
/// (<see cref="InboundMessageWriter"/>).
/// </summary>
internal sealed class DbMailboxPollStore : IMailboxPollStore, IMailboxPollSink
{
    private readonly IServiceScopeFactory _scopes;
    private readonly InboundMessageWriter _writer;
    private readonly IInboundMailSignal _processingSignal;
    private readonly MailboxPollingSettings _settings;
    private readonly TimeProvider _time;

    public DbMailboxPollStore(
        IServiceScopeFactory scopes,
        InboundMessageWriter writer,
        IInboundMailSignal processingSignal,
        IOptions<MailboxPollingSettings> settings,
        TimeProvider time)
    {
        _scopes = scopes;
        _writer = writer;
        _processingSignal = processingSignal;
        _settings = settings.Value;
        _time = time;
    }

    // Milliseconds only: the lease is compared with what the database kept, which has microseconds, and a tick more would never be equal.
    private DateTime Now()
    {
        var ticks = _time.GetUtcNow().UtcDateTime.Ticks;
        return new DateTime(ticks - ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
    }

    // ---- claiming and completing ----

    public async Task<IReadOnlyList<MailboxPollJob>> ClaimDueAsync(int limit, CancellationToken cancellationToken)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        var now = Now();
        var lease = now + _settings.LeaseDuration;

        var dueIds = await Due(db, now)
            .OrderBy(m => m.NextPollAt != null)
            .ThenBy(m => m.NextPollAt)
            .Select(m => m.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);

        var jobs = new List<MailboxPollJob>(dueIds.Count);
        foreach (var id in dueIds)
        {
            // Whoever updates the row first has the mailbox; a mailbox another instance took in the meantime is no longer due and updates nothing.
            var claimed = await Due(db, now).Where(m => m.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.LeaseUntil, (DateTime?)lease), cancellationToken);
            if (claimed != 1)
            {
                continue;
            }

            var row = await db.OrganizerMailboxes.AsNoTracking()
                .Where(m => m.Id == id && m.LeaseUntil == lease && m.BaselineAt != null)
                .FirstOrDefaultAsync(cancellationToken);
            if (row is null)
            {
                continue; // the organizer changed the mailbox between the two statements
            }

            jobs.Add(new MailboxPollJob(
                row.Id,
                row.OrganizerId,
                new MailboxTestedDetails(row.Protocol, row.Host, row.Port, row.Security, row.Username, row.Folder, row.PasswordCipher),
                lease,
                row.UidValidity,
                row.LastUid,
                row.BaselineAt!.Value,
                row.LastSuccessAt,
                row.ConsecutiveFailures,
                now,
                row.UidValidityResetAt));
        }

        return jobs;
    }

    // The mailbox is wanted, was tested, has its starting point, is not switched off, its time has come and nobody holds it.
    private static IQueryable<OrganizerMailbox> Due(TabormatDbContext db, DateTime now) =>
        db.OrganizerMailboxes.Where(m =>
            m.Enabled
            && m.VerifiedAt != null
            && m.BaselineAt != null
            && (m.NextPollAt == null || m.NextPollAt <= now)
            && (m.LeaseUntil == null || m.LeaseUntil < now));

    // A database failure here is the platform's, not the mailbox's: the runner calls this inside its round, where a plain exception would be
    // taken for the organizer's server and counted against the mailbox.
    public Task CompleteSuccessAsync(MailboxPollJob job, MailboxPollProgress progress, CancellationToken cancellationToken) =>
        InScopeAsync(
            async (db, ct) =>
            {
                var now = Now();
                var next = progress.HasMore ? now : now + _settings.Interval;

                // Not an exception when it finds nothing: the mailbox was changed or deleted during the round, and what was stored of it stays stored.
                await Held(db, job).ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.LastPolledAt, (DateTime?)now)
                    .SetProperty(x => x.LastSuccessAt, (DateTime?)now)
                    .SetProperty(x => x.LastErrorCategory, (string?)null)
                    .SetProperty(x => x.ConsecutiveFailures, 0)
                    .SetProperty(x => x.NextPollAt, (DateTime?)next)
                    .SetProperty(x => x.LeaseUntil, (DateTime?)null), ct);
            },
            cancellationToken);

    public async Task<bool> CompleteFailureAsync(MailboxPollJob job, string category, CancellationToken cancellationToken)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        var now = Now();

        var counts = MailboxFailureCategories.CountsAsFailure(category);
        var failures = counts ? job.ConsecutiveFailures + 1 : job.ConsecutiveFailures;
        var disable = counts && failures >= _settings.MaxConsecutiveFailures;
        var next = counts ? now + _settings.DelayAfter(failures) : now + _settings.Interval;

        // The platform stops after the tenth failure in a row and says why; the organizer starts it again by hand (the settings stay as they are).
        var enabled = !disable;
        var disabledReason = disable ? MailboxDisabledReasons.TooManyFailures : null;
        var nextPollAt = disable ? (DateTime?)null : next;

        var written = await Held(db, job).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.LastPolledAt, (DateTime?)now)
            .SetProperty(x => x.LastErrorCategory, (string?)category)
            .SetProperty(x => x.ConsecutiveFailures, failures)
            .SetProperty(x => x.Enabled, enabled)
            .SetProperty(x => x.DisabledReason, disabledReason)
            .SetProperty(x => x.NextPollAt, nextPollAt)
            .SetProperty(x => x.LeaseUntil, (DateTime?)null), cancellationToken);

        // The change of the state: only the statement that held the lease switched it off (the organizer is told about it once, B-265).
        return disable && written == 1;
    }

    public async Task ReleaseAsync(MailboxPollJob job, CancellationToken cancellationToken)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        await Held(db, job).ExecuteUpdateAsync(s => s.SetProperty(x => x.LeaseUntil, (DateTime?)null), cancellationToken);
    }

    // The mailbox of the job, while it still holds the lease of the job.
    private static IQueryable<OrganizerMailbox> Held(TabormatDbContext db, MailboxPollJob job) =>
        db.OrganizerMailboxes.Where(m => m.Id == job.MailboxId && m.LeaseUntil == job.LeaseUntil);

    // ---- what the steps write ----

    public Task StoreImapAsync(MailboxPollJob job, long uid, byte[] raw, CancellationToken cancellationToken) =>
        StoreAsync(
            job,
            InboundMessageSource.Imap,
            raw,
            async (db, ct) => Require(await Held(db, job).ExecuteUpdateAsync(s => s.SetProperty(x => x.LastUid, (long?)uid), ct)),
            cancellationToken);

    public Task StorePop3Async(MailboxPollJob job, string uidl, byte[] raw, CancellationToken cancellationToken) =>
        StoreAsync(
            job,
            InboundMessageSource.Pop3,
            raw,
            async (db, ct) =>
            {
                await HoldAsync(db, job, ct);
                await InsertSeenUidlAsync(db, job.MailboxId, uidl, Now(), ct);
            },
            cancellationToken);

    // The count of the messages left out goes with the move of the cursor in one statement: a round that fails right after has counted what it left out.
    public Task AdvanceImapAsync(MailboxPollJob job, long uid, CancellationToken cancellationToken) =>
        InScopeAsync(
            async (db, ct) => Require(await Held(db, job).ExecuteUpdateAsync(s => s
                .SetProperty(x => x.LastUid, (long?)uid)
                .SetProperty(x => x.SkippedTooLargeCount, x => x.SkippedTooLargeCount + 1), ct)),
            cancellationToken);

    public Task ResetImapAsync(MailboxPollJob job, long uidValidity, long lastUid, CancellationToken cancellationToken) =>
        InScopeAsync(
            async (db, ct) =>
            {
                var now = Now();
                Require(await Held(db, job).ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.UidValidity, (long?)uidValidity)
                    .SetProperty(x => x.LastUid, (long?)lastUid)
                    .SetProperty(x => x.UidValidityResetAt, (DateTime?)now), ct));
            },
            cancellationToken);

    // A database failure here is the platform's, like every other write of the round: not the organizer's server's.
    public Task<IReadOnlySet<string>> LoadSeenUidlsAsync(MailboxPollJob job, CancellationToken cancellationToken) =>
        InScopeAsync<IReadOnlySet<string>>(
            async (db, ct) =>
            {
                var uidls = await db.OrganizerMailboxSeenUids.AsNoTracking()
                    .Where(u => u.MailboxId == job.MailboxId)
                    .Select(u => u.Uidl)
                    .ToListAsync(ct);
                return uidls.ToHashSet(StringComparer.Ordinal);
            },
            cancellationToken);

    public Task ReconcileSeenUidlsAsync(MailboxPollJob job, IReadOnlyCollection<string> listed, CancellationToken cancellationToken) =>
        InScopeAsync(
            async (db, ct) =>
            {
                await HoldAsync(db, job, ct);
                var now = Now();
                var onServer = listed.ToArray();

                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                // Listed again: the clock stops.
                await db.OrganizerMailboxSeenUids
                    .Where(u => u.MailboxId == job.MailboxId && u.MissingSince != null && onServer.Contains(u.Uidl))
                    .ExecuteUpdateAsync(s => s.SetProperty(u => u.MissingSince, (DateTime?)null), ct);
                // Not listed: the clock starts (it keeps its start while the UIDL stays missing).
                await db.OrganizerMailboxSeenUids
                    .Where(u => u.MailboxId == job.MailboxId && u.MissingSince == null && !onServer.Contains(u.Uidl))
                    .ExecuteUpdateAsync(s => s.SetProperty(u => u.MissingSince, (DateTime?)now), ct);
                // Missing for long enough: forgotten. A listing far shorter than what is known (under half of it) is likelier a server that misbehaves than a
                // mailbox that was cleaned out, so it forgets only what has been missing twice as long (a mailbox that really was cleaned out ends with a short
                // list anyway, a day or a week later).
                var known = await db.OrganizerMailboxSeenUids.CountAsync(u => u.MailboxId == job.MailboxId, ct);
                var forgetAfter = onServer.Length * 2 < known ? _settings.Pop3ForgetAfter * 2 : _settings.Pop3ForgetAfter;
                var forgetBefore = now - forgetAfter;
                await db.OrganizerMailboxSeenUids
                    .Where(u => u.MailboxId == job.MailboxId && u.MissingSince != null && u.MissingSince <= forgetBefore)
                    .ExecuteDeleteAsync(ct);
                await transaction.CommitAsync(ct);
            },
            cancellationToken);

    // The UIDL and the count of the messages left out are written together (and fenced by the lease in the same statement as the count).
    public Task MarkPop3SeenAsync(MailboxPollJob job, string uidl, CancellationToken cancellationToken) =>
        InScopeAsync(
            async (db, ct) =>
            {
                var now = Now();
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                Require(await Held(db, job).ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.LastPolledAt, (DateTime?)now)
                    .SetProperty(x => x.SkippedTooLargeCount, x => x.SkippedTooLargeCount + 1), ct));
                await InsertSeenUidlAsync(db, job.MailboxId, uidl, now, ct);
                await transaction.CommitAsync(ct);
            },
            cancellationToken);

    // ---- helpers ----

    private static void Require(int updated)
    {
        if (updated != 1)
        {
            throw new MailboxRoundSupersededException();
        }
    }

    // A write that changes nothing of the mailbox but proves the round still holds it (the stamp of the poll it is anyway).
    private async Task HoldAsync(TabormatDbContext db, MailboxPollJob job, CancellationToken cancellationToken)
    {
        var now = Now();
        Require(await Held(db, job).ExecuteUpdateAsync(s => s.SetProperty(x => x.LastPolledAt, (DateTime?)now), cancellationToken));
    }

    private static Task InsertSeenUidlAsync(TabormatDbContext db, Guid mailboxId, string uidl, DateTime seenAt, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO "OrganizerMailboxSeenUids" ("MailboxId", "Uidl", "SeenAt")
            VALUES ({mailboxId}, {uidl}, {seenAt})
            ON CONFLICT DO NOTHING
            """,
            cancellationToken);

    // Stores the message and the move of the cursor in one commit. A failure of the platform (the disk, the database) is not the mailbox's fault.
    private async Task StoreAsync(
        MailboxPollJob job,
        InboundMessageSource source,
        byte[] raw,
        Func<TabormatDbContext, CancellationToken, Task> moveCursor,
        CancellationToken cancellationToken)
    {
        try
        {
            await _writer.SaveAsync(
                new InboundMessageDraft { OrganizerId = job.OrganizerId, Source = source },
                new ReadOnlySequence<byte>(raw),
                moveCursor,
                cancellationToken);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or MailboxRoundSupersededException or OutOfMemoryException))
        {
            throw new MailboxLocalException(ex);
        }

        // The message is committed; a failing signal changes nothing (the processor finds the row on its next poll).
        try
        {
            _processingSignal.Notify();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Deliberately ignored.
        }
    }

    private async Task InScopeAsync(Func<TabormatDbContext, CancellationToken, Task> action, CancellationToken cancellationToken) =>
        await InScopeAsync<object?>(
            async (db, ct) =>
            {
                await action(db, ct);
                return null;
            },
            cancellationToken);

    private async Task<T> InScopeAsync<T>(Func<TabormatDbContext, CancellationToken, Task<T>> action, CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _scopes.CreateScope();
            return await action(scope.ServiceProvider.GetRequiredService<TabormatDbContext>(), cancellationToken);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or MailboxRoundSupersededException or OutOfMemoryException))
        {
            throw new MailboxLocalException(ex);
        }
    }
}
