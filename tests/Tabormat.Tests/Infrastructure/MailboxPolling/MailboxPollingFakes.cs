using Tabormat.Application.Models;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.MailboxPolling;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Infrastructure.MailboxPolling;

/// <summary>Doubles for the download of the organizers' own mailboxes (E5, D-100): sessions that answer from lists, a sink that records every write.</summary>
internal static class MailboxPollingFakes
{
    public static readonly DateTime Now = new(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);

    public static MailboxPollJob Job(
        MailboxProtocol protocol = MailboxProtocol.Imap, long? uidValidity = 100, long? lastUid = 5, DateTime? baselineAt = null,
        DateTime? lastSuccessAt = null, int failures = 0, string? passwordCipher = "cipher", DateTime? uidValidityResetAt = null) => new(
        Guid.NewGuid(),
        Guid.NewGuid(),
        new MailboxTestedDetails(protocol, "imap.orlici.example", protocol == MailboxProtocol.Pop3 ? 995 : 993, OwnSmtpSecurity.SslOnConnect, "tabor", "INBOX", passwordCipher),
        Now.AddMinutes(3),
        uidValidity,
        lastUid,
        baselineAt ?? Now.AddDays(-3),
        lastSuccessAt,
        failures,
        Now,
        uidValidityResetAt);

    public static MailboxPollingSettings Settings(int perRound = 50) => new() { MaxMessagesPerRound = perRound };

    public const long MaxBytes = 1000;

    public static byte[] Raw(int length = 10, byte fill = 1) => Enumerable.Repeat(fill, length).ToArray();
}

internal sealed class FakeImapSession : IImapSession
{
    public ImapFolderInfo Folder { get; set; } = new(100, 11, 10);

    /// <summary>What the folder holds: the UID with the size the server declares and the bytes a download gives (null = longer than the limit).</summary>
    public SortedDictionary<long, (long DeclaredSize, byte[]? Body)> Messages { get; } = [];

    public long? FirstUidSince { get; set; }

    public DateTime? SinceAsked { get; private set; }

    public List<long> Downloaded { get; } = [];

    public Func<long, Exception?>? FailDownload { get; set; }

    public bool Disposed { get; private set; }

    /// <summary>A download that turns out too long cuts the connection off, as the real session does when the server sends more than it said.</summary>
    public bool AbandonOnTooLong { get; set; }

    public bool Abandoned { get; private set; }

    public FakeImapSession Add(long uid, long declaredSize = 10, byte[]? body = null)
    {
        Messages[uid] = (declaredSize, body ?? MailboxPollingFakes.Raw((int)Math.Min(declaredSize, 100)));
        return this;
    }

    public Task<IReadOnlyList<ImapMessageInfo>> ListAfterAsync(long afterUid, int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ImapMessageInfo>>(Messages.Where(m => m.Key > afterUid).Take(limit).Select(m => new ImapMessageInfo(m.Key, m.Value.DeclaredSize)).ToList());

    public Task<long?> FirstUidSinceAsync(DateTime since, CancellationToken cancellationToken)
    {
        SinceAsked = since;
        return Task.FromResult(FirstUidSince);
    }

    public Task<long?> LastUidAsync(CancellationToken cancellationToken) =>
        Task.FromResult<long?>(Messages.Count == 0 ? null : Messages.Keys.Max());

    public Task<byte[]?> DownloadAsync(long uid, long maxBytes, CancellationToken cancellationToken)
    {
        Downloaded.Add(uid);
        if (FailDownload?.Invoke(uid) is { } failure)
        {
            throw failure;
        }

        var body = Messages[uid].Body;
        var tooLong = body is null || body.Length > maxBytes;
        Abandoned |= tooLong && AbandonOnTooLong;
        return Task.FromResult(tooLong ? null : body);
    }

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }
}

internal sealed class FakePop3Session : IPop3Session
{
    public List<Pop3MessageInfo> Messages { get; } = [];

    public Dictionary<string, byte[]?> Bodies { get; } = [];

    public List<int> Downloaded { get; } = [];

    public Func<string, Exception?>? FailDownload { get; set; }

    public int? ListLimit { get; private set; }

    /// <summary>A download that turns out too long cuts the connection off, as the real session does when the server sends more than it said.</summary>
    public bool AbandonOnTooLong { get; set; }

    public bool Abandoned { get; private set; }

    public FakePop3Session Add(string uidl, long declaredSize = 10, byte[]? body = null)
    {
        Messages.Add(new Pop3MessageInfo(Messages.Count + 1, uidl, declaredSize));
        Bodies[uidl] = body ?? MailboxPollingFakes.Raw((int)Math.Min(declaredSize, 100));
        return this;
    }

    public Task<IReadOnlyList<Pop3MessageInfo>> ListAsync(int maxMessages, CancellationToken cancellationToken)
    {
        ListLimit = maxMessages;
        return Task.FromResult<IReadOnlyList<Pop3MessageInfo>>(Messages.ToList());
    }

    public Task<byte[]?> DownloadAsync(int index, long maxBytes, CancellationToken cancellationToken)
    {
        Downloaded.Add(index);
        var message = Messages.Single(m => m.Index == index);
        if (FailDownload?.Invoke(message.Uidl) is { } failure)
        {
            throw failure;
        }

        var body = Bodies[message.Uidl];
        var tooLong = body is null || body.Length > maxBytes;
        Abandoned |= tooLong && AbandonOnTooLong;
        return Task.FromResult(tooLong ? null : body);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>Records what a round writes, in order, as short lines (<c>store 6</c>, <c>advance 7</c>, <c>reset 101 4</c>, <c>reconcile a,b</c>, <c>seen a</c>…).</summary>
internal sealed class RecordingSink : IMailboxPollSink
{
    public List<string> Writes { get; } = [];

    public HashSet<string> Seen { get; } = [];

    /// <summary>The nth write (1 based) that is refused as a round that was overtaken; 0 = never.</summary>
    public int SupersededAtWrite { get; set; }

    /// <summary>Thrown by every write (a failure of the platform's side, an overtaken round…); null = none.</summary>
    public Exception? FailWith { get; set; }

    private void Write(string line)
    {
        if (FailWith is not null)
        {
            throw FailWith;
        }

        if (SupersededAtWrite > 0 && Writes.Count + 1 >= SupersededAtWrite)
        {
            throw new MailboxRoundSupersededException();
        }

        Writes.Add(line);
    }

    public Task StoreImapAsync(MailboxPollJob job, long uid, byte[] raw, CancellationToken cancellationToken)
    {
        Write($"store {uid}");
        return Task.CompletedTask;
    }

    public Task AdvanceImapAsync(MailboxPollJob job, long uid, CancellationToken cancellationToken)
    {
        Write($"advance {uid}");
        return Task.CompletedTask;
    }

    public Task ResetImapAsync(MailboxPollJob job, long uidValidity, long lastUid, CancellationToken cancellationToken)
    {
        Write($"reset {uidValidity} {lastUid}");
        return Task.CompletedTask;
    }

    public Task<IReadOnlySet<string>> LoadSeenUidlsAsync(MailboxPollJob job, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlySet<string>>(Seen.ToHashSet());

    // What the server lists; the clock of the forgetting is the store's (the database), a step only says what it saw.
    public Task ReconcileSeenUidlsAsync(MailboxPollJob job, IReadOnlyCollection<string> listed, CancellationToken cancellationToken)
    {
        Write($"reconcile {string.Join(',', listed.Order())}");
        return Task.CompletedTask;
    }

    public Task StorePop3Async(MailboxPollJob job, string uidl, byte[] raw, CancellationToken cancellationToken)
    {
        Write($"store {uidl}");
        Seen.Add(uidl);
        return Task.CompletedTask;
    }

    public Task MarkPop3SeenAsync(MailboxPollJob job, string uidl, CancellationToken cancellationToken)
    {
        Write($"seen {uidl}");
        Seen.Add(uidl);
        return Task.CompletedTask;
    }
}
