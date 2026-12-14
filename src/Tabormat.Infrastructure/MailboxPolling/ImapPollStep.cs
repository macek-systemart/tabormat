using Tabormat.Application.Settings;

namespace Tabormat.Infrastructure.MailboxPolling;

/// <summary>
/// One round of an IMAP mailbox (E5, D-100): the messages with a UID above the cursor, the lowest first, at most <c>MaxMessagesPerRound</c>. Each message is
/// stored and the cursor moved to its UID in one commit (<see cref="IMailboxPollSink"/>), so a failure in the middle loses nothing and stores nothing twice.
/// A message bigger than the limit is not downloaded: the cursor moves past it and it is counted. The session only reads (the folder is opened read-only
/// and a message is fetched with BODY.PEEK).
/// </summary>
internal static class ImapPollStep
{
    /// <summary>
    /// A server that changes the UIDVALIDITY again within this time of the last restart of the cursor does it at every session (or is restored again and
    /// again): reading the mail of the last day each time would store it each time (the deduplication catches only the same bytes). The round fails instead.
    /// </summary>
    public static readonly TimeSpan UidValidityRestartCooldown = TimeSpan.FromDays(1);

    public static async Task<MailboxPollProgress> RunAsync(
        IImapSession session,
        MailboxPollJob job,
        IMailboxPollSink sink,
        MailboxPollingSettings settings,
        long maxMessageBytes,
        CancellationToken cancellationToken)
    {
        var cursor = job.LastUid ?? 0;
        if (job.UidValidity != session.Folder.UidValidity)
        {
            // The server renumbered the folder (it was recreated, restored from a backup, migrated): the UIDs the cursor knew mean nothing. Start from the
            // mail of the last day before the last successful round; whatever of it was stored already is dropped by the deduplication of the processing.
            // Twice in a day is not a renumbering but a server that does it all the time: no cursor can follow it.
            if (job.UidValidityResetAt is { } lastReset && job.ClaimedAt - lastReset < UidValidityRestartCooldown)
            {
                throw new MailboxUidValidityUnstableException();
            }

            cursor = await RestartAsync(session, job, sink, cancellationToken);
        }

        var batch = await session.ListAfterAsync(cursor, settings.MaxMessagesPerRound, cancellationToken);
        var stored = 0;
        var skipped = 0;
        foreach (var message in batch)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // The size is the server's claim and only a way to spare the download; the download itself is bounded again.
            var raw = message.Size > maxMessageBytes ? null : await session.DownloadAsync(message.Uid, maxMessageBytes, cancellationToken);
            if (raw is null)
            {
                await sink.AdvanceImapAsync(job, message.Uid, cancellationToken);
                skipped++;
                if (session.Abandoned)
                {
                    // The download was cut off in the middle of an answer (the server sent more than it said): the connection is not used again. The rest
                    // waits for the next round at the usual interval, so a server that does this on purpose is not asked again at once.
                    return new MailboxPollProgress(stored, skipped, false);
                }

                continue;
            }

            await sink.StoreImapAsync(job, message.Uid, raw, cancellationToken);
            stored++;
        }

        return new MailboxPollProgress(stored, skipped, batch.Count >= settings.MaxMessagesPerRound);
    }

    private static async Task<long> RestartAsync(IImapSession session, MailboxPollJob job, IMailboxPollSink sink, CancellationToken cancellationToken)
    {
        // IMAP SINCE has the granularity of a day, so the day of the last success and the day before it are searched; never the mail from before the
        // download was switched on.
        var since = (job.LastSuccessAt ?? job.BaselineAt).AddDays(-1);
        if (since < job.BaselineAt.Date)
        {
            since = job.BaselineAt.Date;
        }

        var first = await session.FirstUidSinceAsync(since, cancellationToken);
        var cursor = first is { } firstUid ? firstUid - 1 : await session.LastUidAsync(cancellationToken) ?? 0;
        await sink.ResetImapAsync(job, session.Folder.UidValidity, cursor, cancellationToken);
        return cursor;
    }
}
