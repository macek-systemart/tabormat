using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Services;

/// <summary>
/// A fixed-text e-mail from the organizer to the parent of an application about a decision the organizer made in the app (the answer to a request for a correction, the confirmation of an early
/// pickup; D-144, D-146). The text is the organizer's words only where it is a note he typed himself: nothing a caller of the MCP chose reaches the parent through here. The e-mail goes out
/// with the identity of the organizer and his signature and leaves a row in the history of the application's e-mails, like the e-mail about a reviewed document.
/// </summary>
public interface IParentNoticeMailer
{
    /// <summary>
    /// Queues the e-mail. <paramref name="plainText"/> is plain text (it is encoded once); <paramref name="application"/> must have its event, the organizer and the parent loaded.
    /// A failure to queue it is not raised: the decision is saved, and the e-mail is a courtesy the parent also finds in the application. Returns whether it was queued.
    /// </summary>
    Task<bool> SendAsync(CampApplication application, string templateCode, string subject, string plainText, Guid correlationId, Guid? sentByUserId, CancellationToken cancellationToken = default);
}

/// <inheritdoc cref="IParentNoticeMailer"/>
public class ParentNoticeMailer(
    IEmailQueueService emailQueue,
    IEmailTemplateRenderer renderer,
    IOrganizerMailIdentityService identities,
    IApplicationEmailLogRepository emailLog,
    TimeProvider time) : IParentNoticeMailer
{
    public async Task<bool> SendAsync(
        CampApplication application, string templateCode, string subject, string plainText, Guid correlationId, Guid? sentByUserId, CancellationToken cancellationToken = default)
    {
        var to = application.Parent?.Email;
        if (string.IsNullOrWhiteSpace(to))
        {
            return false;
        }

        var identity = await identities.GetAsync(application.Camp, cancellationToken);
        var message = new EmailMessage
        {
            TemplateCode = templateCode,
            To = to.Trim(),
            Subject = subject,
            Body = await renderer.AppendSignatureAsync(EmailHtml.TextToHtml(plainText), application.CampId, cancellationToken),
            ReplyTo = identity.ReplyTo,
            ReplyToName = identity.ReplyToName,
            OrganizerId = identity.OrganizerId,
            CorrelationId = correlationId,
        };

        if (!await emailQueue.PublishEmailAsync(message, cancellationToken))
        {
            return false;
        }

        await emailLog.AddAsync(new ApplicationEmailLog
        {
            Id = Guid.NewGuid(),
            ApplicationId = application.Id,
            Subject = subject,
            BodyPreview = EmailLogPreview.Truncate(plainText),
            EmailType = ApplicationEmailType.System,
            SentAt = time.GetUtcNow().UtcDateTime,
            SentByUserId = sentByUserId,
            TemplateCode = templateCode,
            EmailMessageId = message.MessageId,
        }, cancellationToken);
        await emailLog.SaveChangesAsync(cancellationToken);
        return true;
    }
}
