using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Tabormat.Application.Models;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

/// <summary>
/// The one place that writes a line of the e-mail history of an application (<see cref="ApplicationEmailLog"/>), so no sender of e-mail can forget the text, the thread
/// or the attachments. The text is what the parent got (<see cref="EmailPlainText"/>), without what must never be kept: the e-mails of an account (a code of the
/// registration, a reset of a password) have no text here at all, and a link that opens something by itself (a token) is replaced by <see cref="RemovedLink"/>.
/// </summary>
public static partial class SentEmailLog
{
    /// <summary>What stands in the kept text instead of a link with a token.</summary>
    public const string RemovedLink = "[odkaz s přístupem se neukládá]";

    /// <param name="applicationId">The application the e-mail is about.</param>
    /// <param name="message">The e-mail handed to the outbox.</param>
    /// <param name="type">What kind of e-mail the history shows.</param>
    /// <param name="sentAt">When it was queued.</param>
    /// <param name="sentByUserId">Who sent it; null for an e-mail the platform sends by itself.</param>
    /// <param name="preview">The start of the text for the list; the subject when left out.</param>
    /// <param name="threadKey">The thread the e-mail continues (an answer from the mailbox); left out, the e-mail starts one of its own.</param>
    /// <param name="mailTarget">The delivery of this message, without storing the private address.</param>
    public static ApplicationEmailLog Create(
        Guid applicationId, EmailMessage message, ApplicationEmailType type, DateTime sentAt, Guid? sentByUserId, string? preview = null, Guid? threadKey = null,
        ParentMailTarget mailTarget = ParentMailTarget.Account) => new()
    {
        Id = Guid.NewGuid(),
        ApplicationId = applicationId,
        Subject = message.Subject,
        BodyPreview = EmailLogPreview.Truncate(preview ?? message.Subject),
        BodyText = TextOf(message),
        AttachmentNames = string.Join(ApplicationEmailLog.AttachmentNameSeparator, message.Attachments.Select(a => InboundText.Clean(a.FileName, singleLine: true)).Where(name => name.Length > 0)),
        EmailType = type,
        MailTarget = mailTarget,
        ContactFingerprint = mailTarget == ParentMailTarget.Contact ? Fingerprint(message.MessageId, message.To) : null,
        SentAt = sentAt,
        SentByUserId = sentByUserId,
        TemplateCode = message.TemplateCode,
        EmailMessageId = message.MessageId,
        ThreadKey = threadKey ?? message.MessageId
    };

    // A reply can arrive after the parent changed their contact. Compare against this delivery, not the current profile.
    internal static string Fingerprint(Guid messageId, string address) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{messageId:N}:{AccountEmail.Normalize(address)}")));

    /// <summary>The names of the attachments of a line of the history; empty also when they are not known (an e-mail from before 1.1.0).</summary>
    public static IReadOnlyList<string> AttachmentNamesOf(ApplicationEmailLog log) =>
        string.IsNullOrEmpty(log.AttachmentNames) ? [] : log.AttachmentNames.Split(ApplicationEmailLog.AttachmentNameSeparator);

    /// <summary>The text to keep of an e-mail; null for an e-mail of an account, whose text is a secret.</summary>
    internal static string? TextOf(EmailMessage message) =>
        AccountTemplates.Contains(message.TemplateCode)
            ? null
            : Url().Replace(InboundText.Clean(EmailPlainText.FromHtml(message.Body), singleLine: false), url => LetsIn(url.Value) ? RemovedLink : url.Value);

    // The e-mails that let whoever reads them into an account. None of them is about an application today; a text of theirs must not be kept even if one ever is.
    private static readonly HashSet<string> AccountTemplates = new(StringComparer.Ordinal)
    {
        AuthService.PasswordResetTemplate, EmailVerificationService.CodeTemplate, EmailVerificationService.ContactCodeTemplate, EmailVerificationService.ExistingAccountTemplate,
        Interfaces.ITeamService.InvitationTemplate
    };

    // The links of the platform that work for anybody who has them: the reset of a password, the consent of an AI application, a signed document, a backup of the instance.
    private static readonly string[] SecretParts =
        ["#token=", "?token=", "&token=", "#request=", "/api/mcp/links/", "/api/backups/download/", "/api/oauth/requests/"];

    // A link an organizer wrote into his text stays as it is. The confirmation of an address has the code behind the address (#email=…&code=); a plain "code=" is a discount of a shop.
    private static bool LetsIn(string url) =>
        SecretParts.Any(part => url.Contains(part, StringComparison.OrdinalIgnoreCase))
        || (url.Contains("#email=", StringComparison.OrdinalIgnoreCase) && url.Contains("&code=", StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex("""https?://[^\s<>"]+""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Url();
}
