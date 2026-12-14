using Tabormat.Application.Models;

namespace Tabormat.Infrastructure.MailSending;

public interface IEmailSender
{
    /// <summary>Sends the message; the result says which way it went (D-095). A failure throws.</summary>
    Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken = default);
}
