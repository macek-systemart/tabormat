using MailKit.Net.Smtp;
using Tabormat.Application.Models;

namespace Tabormat.Infrastructure.MailSending;

/// <summary>What became of a failed attempt to send an e-mail, as the dispatcher reads it (D-095, D-103).</summary>
internal static class EmailSendFailures
{
    /// <summary>
    /// Failures that trying again does not mend: the message's own data (an invalid recipient address, a damaged attachment) and an SMTP 5xx
    /// refusal of the recipient or of the message. Such an e-mail fails at once. Configuration errors (the sender address, the login, the host and
    /// the port) and outages are tried again: once the configuration is fixed, the e-mail must still go out.
    /// </summary>
    public static bool IsPermanent(Exception ex) => ex switch
    {
        // Only the message's own data, as classified by SmtpEmailSender.BuildMimeMessage. A bare FormatException (e.g. MimeKit.ParseException of a
        // misconfigured Smtp:FromEmail) or ArgumentException (a misconfigured SMTP host or port) is NOT permanent.
        InvalidEmailMessageException => true,
        SmtpCommandException smtp => (int)smtp.StatusCode is >= 500 and < 600 &&
                                     smtp.ErrorCode is SmtpErrorCode.RecipientNotAccepted or SmtpErrorCode.MessageNotAccepted,
        _ => false
    };

    /// <summary>The reason an e-mail failed for good: what kind of error it ended on (<see cref="EmailEventCategories"/>).</summary>
    public static string FinalCategory(Exception ex, bool permanent) => ex switch
    {
        InvalidEmailMessageException => EmailEventCategories.InvalidMessage,
        SmtpCommandException { ErrorCode: SmtpErrorCode.RecipientNotAccepted } when permanent => EmailEventCategories.RecipientRejected,
        SmtpCommandException when permanent => EmailEventCategories.MessageRejected,
        _ => EmailEventCategories.RetriesExhausted
    };

    /// <summary>
    /// The category of a failed attempt and what may be kept of it: the type and the SMTP codes, never the text of the exception (it is what a
    /// server of an organizer, or the network in between, answered).
    /// </summary>
    public static (string Category, string Failure) Classify(Exception ex) => ex switch
    {
        EmailSendException send => (send.Category, send.Failure),
        InvalidEmailMessageException => (EmailEventCategories.InvalidMessage, nameof(InvalidEmailMessageException)),
        _ => (OwnSmtpMailer.Categorize(ex), OwnSmtpMailer.Describe(ex))
    };
}
