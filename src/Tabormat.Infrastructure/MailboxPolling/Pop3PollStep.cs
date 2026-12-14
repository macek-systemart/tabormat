using Tabormat.Application.Settings;

namespace Tabormat.Infrastructure.MailboxPolling;

/// <summary>
/// One round of a POP3 mailbox (E5, D-100). POP3 has no cursor, so the platform keeps the UIDLs it has dealt with: a message whose UIDL is not among them
/// is new. The mailbox is never changed (there is no way to delete in <see cref="IPop3Session"/>), so the messages stay on the server. A UIDL the server
/// has not listed for a long time is forgotten, so the list does not grow without end (not at once: a short or empty listing of a server that misbehaves
/// for a moment would make every message new again; the store waits twice as long for a listing far shorter than what is known). Each message is stored and its UIDL recorded in one commit.
/// </summary>
internal static class Pop3PollStep
{
    public static async Task<MailboxPollProgress> RunAsync(
        IPop3Session session,
        MailboxPollJob job,
        IMailboxPollSink sink,
        MailboxPollingSettings settings,
        long maxMessageBytes,
        CancellationToken cancellationToken)
    {
        var listing = await session.ListAsync(settings.Pop3MaxMessages, cancellationToken);
        var seen = await sink.LoadSeenUidlsAsync(job, cancellationToken);

        // An empty listing says nothing about what the mailbox held (a server that fails to list looks the same as an emptied mailbox, and the UIDLs
        // stay either way: they do not grow): the clock of the forgetting runs only against a listing that shows something.
        if (listing.Count > 0 && seen.Count > 0)
        {
            await sink.ReconcileSeenUidlsAsync(job, listing.Select(m => m.Uidl).ToList(), cancellationToken);
        }

        var fresh = listing.Where(m => !seen.Contains(m.Uidl)).ToList();
        var stored = 0;
        var skipped = 0;
        foreach (var message in fresh.Take(settings.MaxMessagesPerRound))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var raw = message.Size > maxMessageBytes ? null : await session.DownloadAsync(message.Index, maxMessageBytes, cancellationToken);
            if (raw is null)
            {
                await sink.MarkPop3SeenAsync(job, message.Uidl, cancellationToken);
                skipped++;
                if (session.Abandoned)
                {
                    // The download was cut off in the middle of an answer: the connection is not used again, the rest waits for the next round.
                    return new MailboxPollProgress(stored, skipped, false);
                }

                continue;
            }

            await sink.StorePop3Async(job, message.Uidl, raw, cancellationToken);
            stored++;
        }

        return new MailboxPollProgress(stored, skipped, fresh.Count > settings.MaxMessagesPerRound);
    }
}
