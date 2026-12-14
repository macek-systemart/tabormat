using Tabormat.Application.Models;

namespace Tabormat.Infrastructure.MailboxPolling;

/// <summary>The folder as the server describes it when it is opened (IMAP).</summary>
/// <param name="UidValidity">UIDVALIDITY: when it changes, the UIDs the client knows are void.</param>
/// <param name="UidNext">UIDNEXT: the UID the next message gets; null when the server does not say.</param>
/// <param name="Count">The number of messages.</param>
internal sealed record ImapFolderInfo(long UidValidity, long? UidNext, int Count);

/// <summary>A message of an IMAP folder as its summary says: the UID and the size the server declares (foreign input, only a hint to skip a big message).</summary>
internal sealed record ImapMessageInfo(long Uid, long Size);

/// <summary>A message of a POP3 mailbox: its number in this session, the UIDL that stays and the size the server declares.</summary>
internal sealed record Pop3MessageInfo(int Index, string Uidl, long Size);

/// <summary>
/// A connected, signed-in, read-only view of an IMAP folder (E5, D-100). Nothing here writes to the server: the folder is opened read-only and a message
/// is fetched without setting a flag. The sizes and the dates are what the server says (foreign input); <see cref="DownloadAsync"/> bounds the bytes it
/// reads itself.
/// </summary>
internal interface IImapSession : IAsyncDisposable
{
    ImapFolderInfo Folder { get; }

    /// <summary>
    /// True once a download was cut off because the message turned out longer than the limit although the server did not say so (the connection is
    /// then in the middle of an answer): the session is not used any more and the round ends, the rest is for the next one.
    /// </summary>
    bool Abandoned { get; }

    /// <summary>The messages with a UID above <paramref name="afterUid"/>, the lowest UID first, at most <paramref name="limit"/>.</summary>
    Task<IReadOnlyList<ImapMessageInfo>> ListAfterAsync(long afterUid, int limit, CancellationToken cancellationToken);

    /// <summary>The lowest UID of a message the server has held since <paramref name="since"/> (a date: IMAP SINCE has no time); null when there is none.</summary>
    Task<long?> FirstUidSinceAsync(DateTime since, CancellationToken cancellationToken);

    /// <summary>The highest UID of the folder, null when it is empty (for a server that does not say UIDNEXT).</summary>
    Task<long?> LastUidAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The raw message exactly as the server holds it; null when it is longer than <paramref name="maxBytes"/>. The server's claim about the size is never
    /// trusted: the part asked for is limited to <paramref name="maxBytes"/> + 1 bytes and what a server sends beyond it is not read (the memory holds at most
    /// the limit, not the message the server wants to send).
    /// </summary>
    Task<byte[]?> DownloadAsync(long uid, long maxBytes, CancellationToken cancellationToken);
}

/// <summary>A connected, signed-in view of a POP3 mailbox (E5, D-100). It never deletes: there is no method for it.</summary>
internal interface IPop3Session : IAsyncDisposable
{
    /// <summary>The same as <see cref="IImapSession.Abandoned"/>: a download was cut off, the round ends.</summary>
    bool Abandoned { get; }

    /// <summary>
    /// Every message of the mailbox with its UIDL and size, in the order of the server.
    /// </summary>
    /// <exception cref="MailboxUidlNotSupportedException">The server has no UIDL.</exception>
    /// <exception cref="MailboxTooLargeException">The mailbox holds more than <paramref name="maxMessages"/> messages.</exception>
    Task<IReadOnlyList<Pop3MessageInfo>> ListAsync(int maxMessages, CancellationToken cancellationToken);

    /// <summary>The raw message; null when it is longer than <paramref name="maxBytes"/> (the reading is cut off there, the session is then <see cref="Abandoned"/>).</summary>
    Task<byte[]?> DownloadAsync(int index, long maxBytes, CancellationToken cancellationToken);
}

/// <summary>Opens the sessions: through the guard against the platform's own network, to the address it checked, TLS required, every step bounded.</summary>
internal interface IMailboxConnector
{
    /// <exception cref="Tabormat.Application.Security.MailHostNotAllowedException">The guard refuses the host or the port.</exception>
    /// <exception cref="MailboxFolderNotFoundException">The folder does not exist.</exception>
    Task<IImapSession> OpenImapAsync(MailboxConnection connection, CancellationToken cancellationToken);

    Task<IPop3Session> OpenPop3Async(MailboxConnection connection, CancellationToken cancellationToken);
}

/// <summary>The IMAP folder does not exist.</summary>
internal sealed class MailboxFolderNotFoundException : Exception
{
    public MailboxFolderNotFoundException() : base("The folder does not exist.")
    {
    }
}

/// <summary>The POP3 server has no UIDL command.</summary>
internal sealed class MailboxUidlNotSupportedException : Exception
{
    public MailboxUidlNotSupportedException() : base("The server has no UIDL.")
    {
    }
}

/// <summary>The IMAP server renumbers the folder (UIDVALIDITY) again soon after the platform restarted its cursor for the last renumbering.</summary>
internal sealed class MailboxUidValidityUnstableException : Exception
{
    public MailboxUidValidityUnstableException() : base("The server keeps renumbering the folder.")
    {
    }
}

/// <summary>The POP3 mailbox holds more messages than the platform follows.</summary>
internal sealed class MailboxTooLargeException : Exception
{
    public MailboxTooLargeException() : base("The mailbox holds too many messages.")
    {
    }
}

/// <summary>
/// The server sent more in one round of the session (the log-in, the listings, the searches; a message and a POP3 listing have their own bytes on top) than
/// the platform reads (<see cref="ServerAnswerBudget"/>).
/// </summary>
internal sealed class MailboxAnswerTooLargeException : Exception
{
    public MailboxAnswerTooLargeException() : base("The server sent a longer answer than the platform reads.")
    {
    }
}

/// <summary>
/// A failure on the platform's side while a mailbox was downloaded (the database, the disk): it is not the fault of the organizer's server and never
/// counts against the mailbox. The inner exception is ours.
/// </summary>
internal sealed class MailboxLocalException : Exception
{
    public MailboxLocalException(Exception inner) : base("A step of the download failed on the platform's side.", inner)
    {
    }
}
