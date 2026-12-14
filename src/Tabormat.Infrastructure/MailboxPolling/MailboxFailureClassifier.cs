using System.Net.Sockets;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Pop3;
using MailKit.Security;
using Tabormat.Application.Security;
using Tabormat.Shared;

namespace Tabormat.Infrastructure.MailboxPolling;

/// <summary>
/// What a failure of a connection to an organizer's mailbox was (E5, D-100): the category and what the log may say. The server of the organizer writes
/// into its answers what it likes, so neither the text of an exception nor the answer of the server is ever kept: the category is what the database,
/// the log and the organizer get, and the log gets also the type of the exception and, for a refused IMAP command, its response kind.
/// </summary>
internal static class MailboxFailureClassifier
{
    public static string Categorize(Exception ex) => ex switch
    {
        MailHostNotAllowedException => MailboxFailureCategories.HostNotAllowed,
        MailboxFolderNotFoundException or FolderNotFoundException => MailboxFailureCategories.FolderNotFound,
        MailboxUidlNotSupportedException => MailboxFailureCategories.UidlNotSupported,
        MailboxTooLargeException => MailboxFailureCategories.MailboxTooLarge,
        MailboxAnswerTooLargeException => MailboxFailureCategories.AnswerTooLarge,
        MailboxUidValidityUnstableException => MailboxFailureCategories.UidValidityUnstable,
        OperationCanceledException or TimeoutException => MailboxFailureCategories.Timeout,
        SocketException { SocketErrorCode: SocketError.TimedOut } => MailboxFailureCategories.Timeout,
        SocketException => MailboxFailureCategories.ConnectionFailed,
        SslHandshakeException or System.Security.Authentication.AuthenticationException => MailboxFailureCategories.TlsFailed,
        MailKit.Security.AuthenticationException or ServiceNotAuthenticatedException => MailboxFailureCategories.AuthenticationFailed,
        // MailKit: "The IMAP server does not support the STARTTLS extension." (TLS is required) and, for POP3, "The POP3 server does not support the UIDL extension."
        NotSupportedException when ex.Message.Contains("UIDL", StringComparison.OrdinalIgnoreCase) => MailboxFailureCategories.UidlNotSupported,
        NotSupportedException when ex.Message.Contains("STARTTLS", StringComparison.OrdinalIgnoreCase) => MailboxFailureCategories.TlsFailed,
        NotSupportedException when ex.Message.Contains("authentication", StringComparison.OrdinalIgnoreCase) => MailboxFailureCategories.AuthenticationFailed,
        ImapCommandException or Pop3CommandException => MailboxFailureCategories.ServerRejected,
        ProtocolException => MailboxFailureCategories.ProtocolError,
        ServiceNotConnectedException or IOException => MailboxFailureCategories.ConnectionFailed,
        _ => MailboxFailureCategories.Unknown
    };

    /// <summary>What a failure was, for the log: the type, for a refused IMAP command its response kind. The text is the server's and stays out.</summary>
    public static string Describe(Exception ex) =>
        ex is ImapCommandException command ? $"{command.GetType().Name} {command.Response}" : ex.GetType().Name;
}
