using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;

namespace Tabormat.Infrastructure.MailSending;

/// <summary>
/// The sender of the public demo (<c>Demo:Enabled</c>, in place of <see cref="SmtpEmailSender"/>): it never opens a connection, it keeps a copy of the e-mail in
/// <see cref="TabormatDbContext.DemoEmails"/> (the recipient, the subject, the HTML and the text part the SMTP sender would build, the names of the attachments
/// but not their content) and answers <see cref="EmailRoute.Demo"/>. A value longer than its column is cut, so a copy never fails for its length and the e-mail
/// is not tried again and again. The copy shares the scope (and the database context) of the dispatcher; it is saved alone and not kept tracked.
/// </summary>
public sealed class DemoEmailSender(TabormatDbContext db, TimeProvider time, ILogger<DemoEmailSender> logger) : IEmailSender
{
    public async Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        var copy = ToCopy(message, time.GetUtcNow().UtcDateTime);
        db.DemoEmails.Add(copy);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            db.Entry(copy).State = EntityState.Detached;
        }

        // Personal data stay out of Information logs (as in SmtpEmailSender): the masked recipient, never the subject.
        logger.LogInformation("Email {MessageId} to {Recipient} kept by the demo, not sent", message.MessageId, EmailAddressMasking.Mask(message.To));
        return new EmailSendResult(EmailRoute.Demo);
    }

    /// <summary>The copy of <paramref name="message"/> as the demo keeps it, every text cut to its column.</summary>
    internal static DemoEmail ToCopy(EmailMessage message, DateTime createdAt)
    {
        var address = message.To.Trim();
        var name = message.ToName.Trim();
        var attachments = message.Attachments
            .Select(a => OneLine(a.FileName))
            .Where(n => n.Length > 0)
            .ToList();

        return new DemoEmail
        {
            Id = Guid.NewGuid(),
            MessageId = message.MessageId,
            OrganizerId = message.OrganizerId ?? message.NoticeToOrganizerId,
            Recipients = Cut(string.IsNullOrEmpty(name) || name == address ? address : $"{OneLine(name)} <{address}>", DemoEmail.RecipientsMaxLength),
            RecipientsNormalized = Cut($";{address.ToLowerInvariant()};", DemoEmail.RecipientsMaxLength),
            Subject = Cut(OneLine(message.Subject), DemoEmail.SubjectMaxLength),
            HtmlBody = message.Body,
            TextBody = SmtpEmailSender.HtmlToPlainText(message.Body),
            AttachmentNames = attachments.Count == 0
                ? null
                : Cut(string.Join(DemoEmail.AttachmentNameSeparator, attachments), DemoEmail.AttachmentNamesMaxLength),
            CreatedAt = createdAt,
        };
    }

    private static string OneLine(string? value) =>
        string.Concat((value ?? string.Empty).Select(c => char.IsControl(c) ? ' ' : c)).Trim();

    private static string Cut(string value, int maxLength) => value.Length <= maxLength ? value : value[..maxLength];
}
