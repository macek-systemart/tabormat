using Tabormat.Application.Models;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// Tries an organizer's own SMTP server (D-097): through <see cref="Security.IExternalMailHostPolicy"/> and a connection to the address it
/// checked, TLS required, the login and a test e-mail, with short time limits. Everything about the server is the organizer's input, so the
/// result is a category and the text the server answered stays out of it and out of the log.
/// </summary>
public interface IOwnSmtpTester
{
    /// <exception cref="OperationCanceledException">The caller gave up (an aborted request); a timeout is a <see cref="OwnSmtpTestResult"/>.</exception>
    Task<OwnSmtpTestResult> TestAsync(OwnSmtpTestRequest request, CancellationToken cancellationToken = default);
}
