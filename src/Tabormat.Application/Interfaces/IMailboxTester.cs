using Tabormat.Application.Models;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// Tries an organizer's own mailbox (E5, D-100): through <see cref="Security.IExternalMailHostPolicy"/> and a connection to the address it checked, TLS
/// required, the login, the folder, the number of messages, and with <c>includeBaseline</c> the starting point of the download. Everything about the
/// server is the organizer's input, so the result is a category and the text the server answered stays out of it and out of the log. Reads only.
/// </summary>
public interface IMailboxTester
{
    /// <exception cref="OperationCanceledException">The caller gave up (an aborted request); a timeout is a <see cref="MailboxTestResult"/>.</exception>
    Task<MailboxTestResult> TestAsync(MailboxConnection connection, bool includeBaseline, CancellationToken cancellationToken = default);
}

/// <summary>Wakes the download of the mailboxes so that a mailbox that was just tested, or asked for, need not wait for the next tick.</summary>
public interface IMailboxPollSignal
{
    void Notify();
}
