using System.Net.Sockets;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Pop3;
using MailKit.Search;
using MailKit.Security;
using Microsoft.Extensions.Options;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.MailSending;
using Tabormat.Infrastructure.Services;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.MailboxPolling;

/// <summary>
/// Opens the sessions to an organizer's own mailbox with MailKit (E5, D-100), the same way the test and the download both need: the host passes
/// <see cref="IExternalMailHostPolicy"/> (the guard against the platform's own network, <c>MailProtocol.Imap</c> or <c>Pop3</c> ports) and the
/// connection goes to the address it checked, never to the name again (DNS rebinding); TLS is required (only the dev/e2e relaxation
/// <c>MailSecurity:AllowPrivateHosts</c> lets a STARTTLS server without it through); every step is bounded. A session only reads.
/// </summary>
internal sealed class MailKitMailboxConnector : IMailboxConnector
{
    /// <summary>A limit for one network operation (the answer to one command, one read).</summary>
    private const int OperationTimeoutMs = 30_000;

    /// <summary>
    /// The bytes the server may send in one round for everything that is not a message (<see cref="ServerAnswerBudget"/>): the log-in with the opening of
    /// the folder, the windows of the listing, the search. The longest of them a mailbox needs is the search of the first round, a UID (at most 11 bytes)
    /// for every message since a date: 16 MiB is more than a million of them. A message gets its limit on top.
    /// </summary>
    internal const long AnswerLimitBytes = 16L * 1024 * 1024;

    /// <summary>A line of a POP3 listing (UIDL: the number, a UIDL of at most 70 characters; LIST: the number and the size) is far shorter.</summary>
    private const long Pop3ListingLineBytes = 128;

    private static readonly TimeSpan DisconnectTimeout = TimeSpan.FromSeconds(5);

    private readonly IExternalMailHostPolicy _hostPolicy;
    private readonly TimeSpan _connectTimeout;

    public MailKitMailboxConnector(IExternalMailHostPolicy hostPolicy, IOptions<MailboxPollingSettings> settings)
    {
        _hostPolicy = hostPolicy;
        _connectTimeout = TimeSpan.FromSeconds(settings.Value.ConnectTimeoutSeconds);
    }

    public async Task<IImapSession> OpenImapAsync(MailboxConnection connection, CancellationToken cancellationToken)
    {
        var endpoint = await _hostPolicy.ValidateAsync(connection.Host, connection.Port, MailProtocol.Imap, cancellationToken);
        Socket? socket = null;
        try
        {
            using var connectDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            connectDeadline.CancelAfter(_connectTimeout);
            socket = await MailSocketConnector.ConnectAsync(endpoint, connectDeadline.Token);
            return await StartImapAsync(
                socket,
                (client, token) => client.ConnectAsync(socket, endpoint.Host, endpoint.Port, SecurityOf(connection.Security), token),
                connection,
                connectDeadline.Token,
                cancellationToken);
        }
        catch
        {
            socket?.Dispose();
            throw;
        }
    }

    /// <summary>The session over a stream that is already there (the tests give a pipe: no network, no antivirus that filters the loopback).</summary>
    internal Task<IImapSession> OpenImapOnStreamAsync(Stream stream, MailboxConnection connection, CancellationToken cancellationToken) =>
        StartImapAsync(
            stream,
            (client, token) => client.ConnectAsync(stream, connection.Host, connection.Port, SecurityOf(connection.Security), token),
            connection,
            cancellationToken,
            cancellationToken);

    private static async Task<IImapSession> StartImapAsync(
        IDisposable transport,
        Func<ImapClient, CancellationToken, Task> connect,
        MailboxConnection connection,
        CancellationToken connectToken,
        CancellationToken cancellationToken)
    {
        ImapClient? client = null;
        var budget = new ServerAnswerBudget(AnswerLimitBytes);
        try
        {
            client = new ExternalImapClient(budget) { Timeout = OperationTimeoutMs };
            await connect(client, connectToken);
            await client.AuthenticateAsync(connection.Username, connection.Password, cancellationToken);

            var folder = connection.Folder.Equals("INBOX", StringComparison.OrdinalIgnoreCase)
                ? client.Inbox
                : await client.GetFolderAsync(connection.Folder, cancellationToken);
            // Read-only (EXAMINE): the server refuses every change of the folder, whatever the client would ask.
            await folder.OpenAsync(FolderAccess.ReadOnly, cancellationToken);

            var info = new ImapFolderInfo(folder.UidValidity, folder.UidNext is { IsValid: true } next ? next.Id : null, folder.Count);
            return new ImapSession(client, transport, folder, info, budget);
        }
        catch (Exception ex)
        {
            client?.Dispose();
            transport.Dispose();
            ThrowIfOverBudget(budget, ex);
            throw;
        }
    }

    public async Task<IPop3Session> OpenPop3Async(MailboxConnection connection, CancellationToken cancellationToken)
    {
        var endpoint = await _hostPolicy.ValidateAsync(connection.Host, connection.Port, MailProtocol.Pop3, cancellationToken);
        Socket? socket = null;
        try
        {
            using var connectDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            connectDeadline.CancelAfter(_connectTimeout);
            socket = await MailSocketConnector.ConnectAsync(endpoint, connectDeadline.Token);
            return await StartPop3Async(
                socket,
                (client, token) => client.ConnectAsync(socket, endpoint.Host, endpoint.Port, SecurityOf(connection.Security), token),
                connection,
                connectDeadline.Token,
                cancellationToken);
        }
        catch
        {
            socket?.Dispose();
            throw;
        }
    }

    /// <summary>The session over a stream that is already there (the tests give a pipe).</summary>
    internal Task<IPop3Session> OpenPop3OnStreamAsync(Stream stream, MailboxConnection connection, CancellationToken cancellationToken) =>
        StartPop3Async(
            stream,
            (client, token) => client.ConnectAsync(stream, connection.Host, connection.Port, SecurityOf(connection.Security), token),
            connection,
            cancellationToken,
            cancellationToken);

    private static async Task<IPop3Session> StartPop3Async(
        IDisposable transport,
        Func<Pop3Client, CancellationToken, Task> connect,
        MailboxConnection connection,
        CancellationToken connectToken,
        CancellationToken cancellationToken)
    {
        Pop3Client? client = null;
        var budget = new ServerAnswerBudget(AnswerLimitBytes);
        try
        {
            client = new ExternalPop3Client(budget) { Timeout = OperationTimeoutMs };
            await connect(client, connectToken);
            await client.AuthenticateAsync(connection.Username, connection.Password, cancellationToken);
            return new Pop3Session(client, transport, budget);
        }
        catch (Exception ex)
        {
            client?.Dispose();
            transport.Dispose();
            ThrowIfOverBudget(budget, ex);
            throw;
        }
    }

    /// <summary>
    /// A step that took the round over its budget fails as <see cref="MailboxAnswerTooLargeException"/>, whatever MailKit made of the interruption of its reading
    /// (it may wrap it or end with an error of its own).
    /// </summary>
    private static void ThrowIfOverBudget(ServerAnswerBudget budget, Exception ex)
    {
        if (budget.Exceeded && ex is not MailboxAnswerTooLargeException)
        {
            throw new MailboxAnswerTooLargeException();
        }
    }

    /// <summary>A step of a session that reads from the server within the budget of the round.</summary>
    private static async Task<T> BoundedAsync<T>(ServerAnswerBudget budget, Func<Task<T>> step)
    {
        try
        {
            return await step();
        }
        catch (Exception ex)
        {
            ThrowIfOverBudget(budget, ex);
            throw;
        }
    }

    /// <summary>TLS is required (<see cref="MailTransportSecurity"/>). Only the dev/e2e relaxation lets a STARTTLS server that does not offer it through (test servers have no certificate).</summary>
    private SecureSocketOptions SecurityOf(OwnSmtpSecurity security) =>
        MailTransportSecurity.Of(security == OwnSmtpSecurity.SslOnConnect, _hostPolicy.IsRelaxed);

    /// <summary>
    /// Watches a download that MailKit buffers whole (it gives the stream only when the answer is complete): as soon as the part that is being read is
    /// announced or turns out longer than the limit, the download is cancelled, so a server that lies about the size cannot fill the memory with one
    /// message. After the cancellation the connection is in the middle of an answer and is not used again.
    /// </summary>
    internal sealed class SizeGuard(long limit, CancellationToken outer) : ITransferProgress, IDisposable
    {
        private readonly CancellationTokenSource _cancel = CancellationTokenSource.CreateLinkedTokenSource(outer);
        private volatile bool _exceeded;

        public CancellationToken Token => _cancel.Token;

        /// <summary>The download was cut off by the guard (not by the caller's own cancellation).</summary>
        public bool Exceeded => _exceeded && !outer.IsCancellationRequested;

        public void Report(long bytesTransferred, long totalSize)
        {
            if (totalSize > limit || bytesTransferred > limit)
            {
                Trip();
            }
        }

        public void Report(long bytesTransferred)
        {
            if (bytesTransferred > limit)
            {
                Trip();
            }
        }

        private void Trip()
        {
            _exceeded = true;
            _cancel.Cancel();
        }

        public void Dispose() => _cancel.Dispose();
    }

    /// <summary>Reads a stream whole unless it is longer than <paramref name="maxBytes"/>: then null, and the rest is not read.</summary>
    internal static async Task<byte[]?> ReadBoundedAsync(Stream stream, long maxBytes, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81_920];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static async ValueTask DisconnectAsync(IMailService client)
    {
        try
        {
            if (client.IsConnected)
            {
                using var timeout = new CancellationTokenSource(DisconnectTimeout);
                await client.DisconnectAsync(true, timeout.Token);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The mailbox has been read; a goodbye that fails changes nothing.
        }
    }

    private sealed class ImapSession : IImapSession
    {
        /// <summary>The first window of UIDs one request asks about is at least this wide (and at least four times the messages a round takes).</summary>
        private const int MinUidWindow = 256;

        /// <summary>The window doubles over a stretch of UIDs with no message up to this width, so one answer stays small.</summary>
        private const int MaxUidWindow = 8_192;

        private readonly ImapClient _client;
        private readonly IDisposable _transport;
        private readonly IMailFolder _folder;
        private readonly ServerAnswerBudget _budget;

        public ImapSession(ImapClient client, IDisposable transport, IMailFolder folder, ImapFolderInfo info, ServerAnswerBudget budget)
        {
            _client = client;
            _transport = transport;
            _folder = folder;
            _budget = budget;
            Folder = info;
        }

        public ImapFolderInfo Folder { get; }

        public bool Abandoned { get; private set; }

        public async Task<IReadOnlyList<ImapMessageInfo>> ListAfterAsync(long afterUid, int limit, CancellationToken cancellationToken)
        {
            if (afterUid >= uint.MaxValue - 1)
            {
                return [];
            }

            // Never "n:*": a folder with hundreds of thousands of messages would answer with all of them. The UIDs are read in windows from the cursor up
            // to the last UID the folder had when it was opened (UIDNEXT − 1), until the round has as many messages as it takes; a stretch of UIDs with
            // no message in it (deleted mail) is crossed in ever wider windows.
            var highest = Folder.UidNext is { } next ? next - 1 : await LastUidAsync(cancellationToken) ?? 0;
            highest = Math.Min(highest, uint.MaxValue - 1);
            var messages = new List<ImapMessageInfo>();
            var start = afterUid + 1;
            var window = Math.Max(MinUidWindow, limit * 4L);
            while (messages.Count < limit && start <= highest)
            {
                var end = Math.Min(start + window - 1, highest);
                var range = new UniqueIdRange(new UniqueId((uint)start), new UniqueId((uint)end));
                var summaries = await BoundedAsync(_budget, () => _folder.FetchAsync(range, MessageSummaryItems.UniqueId | MessageSummaryItems.Size, cancellationToken));
                messages.AddRange(summaries
                    .Where(s => s.UniqueId.IsValid && s.UniqueId.Id >= start && s.UniqueId.Id <= end)
                    .OrderBy(s => s.UniqueId.Id)
                    .Select(s => new ImapMessageInfo(s.UniqueId.Id, s.Size ?? 0)));
                start = end + 1;
                window = Math.Min(window * 2, MaxUidWindow);
            }

            return messages.Take(limit).ToList();
        }

        public async Task<long?> FirstUidSinceAsync(DateTime since, CancellationToken cancellationToken)
        {
            var found = await BoundedAsync(_budget, () => _folder.SearchAsync(SearchQuery.DeliveredAfter(since.Date), cancellationToken));
            return found.Count == 0 ? null : found.Min(uid => (long)uid.Id);
        }

        public async Task<long?> LastUidAsync(CancellationToken cancellationToken)
        {
            if (_folder.Count == 0)
            {
                return null;
            }

            var last = await BoundedAsync(_budget, () => _folder.FetchAsync(_folder.Count - 1, -1, MessageSummaryItems.UniqueId, cancellationToken));
            return last.Count == 0 ? null : last.Max(s => (long)s.UniqueId.Id);
        }

        public async Task<byte[]?> DownloadAsync(long uid, long maxBytes, CancellationToken cancellationToken)
        {
            // The message as the server holds it, fetched with BODY.PEEK (the \Seen flag is not set): the bytes are not parsed and written again, so
            // they stay the same bytes (the deduplication and the DKIM signature depend on them). Only the first limit + 1 bytes are asked for
            // (BODY.PEEK[]<0.n>), so a message over the limit costs the limit, whatever size the server announced; one byte over is enough to know it
            // is too long. A server that sends more than it was asked for is cut off by the guard.
            using var guard = new SizeGuard(maxBytes + 1, cancellationToken);
            using var allowance = _budget.Allow(maxBytes + 1);
            try
            {
                using var stream = await _folder.GetStreamAsync(new UniqueId((uint)uid), string.Empty, 0, maxBytes + 1, guard.Token, guard);
                return await ReadBoundedAsync(stream, maxBytes, cancellationToken);
            }
            catch (Exception ex) when (guard.Exceeded && !_budget.Exceeded && ex is OperationCanceledException or IOException or ImapProtocolException)
            {
                Abandoned = true;
                return null;
            }
            catch (Exception ex)
            {
                ThrowIfOverBudget(_budget, ex);
                throw;
            }
        }

        public async ValueTask DisposeAsync()
        {
            await DisconnectAsync(_client);
            _client.Dispose();
            _transport.Dispose();
        }
    }

    private sealed class Pop3Session : IPop3Session
    {
        private readonly Pop3Client _client;
        private readonly IDisposable _transport;
        private readonly ServerAnswerBudget _budget;

        public Pop3Session(Pop3Client client, IDisposable transport, ServerAnswerBudget budget)
        {
            _client = client;
            _transport = transport;
            _budget = budget;
        }

        public async Task<IReadOnlyList<Pop3MessageInfo>> ListAsync(int maxMessages, CancellationToken cancellationToken)
        {
            if (!_client.Capabilities.Contains(Pop3Capability.UIDL))
            {
                throw new MailboxUidlNotSupportedException();
            }

            var count = _client.Count;
            if (count > maxMessages)
            {
                throw new MailboxTooLargeException();
            }

            if (count == 0)
            {
                return [];
            }

            // Each listing has a line for every message, so the two get bytes for as many messages as the mailbox may hold on top of the round's.
            IList<string> uidls;
            IList<long> sizes;
            using (_budget.Allow(2 * maxMessages * Pop3ListingLineBytes))
            {
                uidls = await BoundedAsync(_budget, () => _client.GetMessageUidsAsync(cancellationToken));
                sizes = await BoundedAsync(_budget, () => _client.GetMessageSizesAsync(cancellationToken));
            }

            // STAT is the only number compared with the limit before the lists are read, and what a server lists is its own word: the lists have to be as
            // long as STAT said, or a server that says one message and lists millions would put them all into the seen set of the mailbox. A protocol error
            // (the server's fault, so it counts), not an exception of ours that would fall into "unknown".
            if (uidls.Count != count || sizes.Count != count)
            {
                throw new Pop3ProtocolException("The listings of the POP3 server do not match the number of messages it reported.");
            }

            var messages = new List<Pop3MessageInfo>(uidls.Count);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < uidls.Count; index++)
            {
                var uidl = uidls[index];
                if (!IsUsableUidl(uidl))
                {
                    throw new Pop3ProtocolException("The POP3 server gave an unusable UIDL.");
                }

                // A server that repeats a UIDL is told apart by the first of them.
                if (seen.Add(uidl))
                {
                    messages.Add(new Pop3MessageInfo(index, uidl, sizes[index]));
                }
            }

            return messages;
        }

        /// <summary>
        /// RFC 1939: a UIDL is one to 70 characters from 0x21 to 0x7E (printable, no space). The kept length is wider (<c>UidlMaxLength</c>); anything outside
        /// the range is no UIDL and would be refused by the database as text (a NUL, 22021), which counts against nobody and so would be tried for ever.
        /// </summary>
        private static bool IsUsableUidl(string? uidl) =>
            !string.IsNullOrEmpty(uidl)
            && uidl.Length <= Domain.Entities.OrganizerMailboxSeenUid.UidlMaxLength
            && uidl.All(c => c is >= '!' and <= '~');

        public bool Abandoned { get; private set; }

        public async Task<byte[]?> DownloadAsync(int index, long maxBytes, CancellationToken cancellationToken)
        {
            // POP3 cannot ask for a part of a message: the guard cancels the download as soon as more than the limit has arrived.
            using var guard = new SizeGuard(maxBytes, cancellationToken);
            using var allowance = _budget.Allow(maxBytes);
            try
            {
                using var stream = await _client.GetStreamAsync(index, false, guard.Token, guard);
                return await ReadBoundedAsync(stream, maxBytes, cancellationToken);
            }
            catch (Exception ex) when (guard.Exceeded && !_budget.Exceeded && ex is OperationCanceledException or IOException or Pop3ProtocolException)
            {
                Abandoned = true;
                return null;
            }
            catch (Exception ex)
            {
                ThrowIfOverBudget(_budget, ex);
                throw;
            }
        }

        public async ValueTask DisposeAsync()
        {
            // QUIT only: nothing was marked for deletion, so nothing is deleted.
            await DisconnectAsync(_client);
            _client.Dispose();
            _transport.Dispose();
        }
    }
}
