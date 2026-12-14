using System.Text.Json.Serialization;

namespace Tabormat.Application.Models;

/// <summary>
/// What became of an e-mail, made by the outbox dispatcher and applied to the database by <c>IEmailEventProcessor</c> (D-095, D-097: the delivery
/// status of the application's e-mail log, the failure banner of the organizer's own SMTP). One final event per message: delivered
/// (<see cref="EmailEventStatus.Sent"/>, <see cref="EmailEventStatus.SentViaOwnSmtp"/>), kept by the public demo instead
/// (<see cref="EmailEventStatus.CapturedInDemo"/>) or given up (<see cref="EmailEventStatus.Failed"/>);
/// an attempt of the organizer's own server that failed and will be tried again is <see cref="EmailEventStatus.AttemptFailed"/>, so that the
/// banner does not wait for the last attempt. The event holds no address, subject or text.
/// </summary>
public class EmailEvent
{
    /// <summary><see cref="EmailMessage.MessageId"/> of the e-mail.</summary>
    public Guid MessageId { get; set; }

    public Guid CorrelationId { get; set; }

    public EmailEventStatus Status { get; set; }

    /// <summary>
    /// Why the e-mail did not go: the cause of an <see cref="EmailEventStatus.AttemptFailed"/> or the reason of <see cref="EmailEventStatus.Failed"/>;
    /// a text of <see cref="EmailEventCategories"/>, null for a delivery. It is a string so that a category added later does not break a reader.
    /// </summary>
    public string? Category { get; set; }

    /// <summary>The id the SMTP server answered with (<c>250 Ok {id}</c>, Amazon SES); null when the answer holds none.</summary>
    public string? ProviderMessageId { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>
    /// The organizer whose own SMTP server the e-mail went (or was meant to go) through; null for an e-mail sent through the SMTP server of the
    /// instance. The failure or the success of the own server is recorded for this organizer, also for an e-mail that has no row in the e-mail history.
    /// </summary>
    public Guid? OrganizerId { get; set; }
}

/// <summary>On the wire the name is written, not the number.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum EmailEventStatus
{
    /// <summary>Sent through the SMTP server of the instance.</summary>
    Sent,

    /// <summary>Sent through the organizer's own SMTP server.</summary>
    SentViaOwnSmtp,

    /// <summary>
    /// An attempt through the organizer's own SMTP server failed (<see cref="EmailEvent.Category"/>); the e-mail is tried again later and nothing else sends it.
    /// It changes no delivery status, it only raises the banner of the own server.
    /// </summary>
    AttemptFailed,

    /// <summary>Given up: a permanent error or the attempts are used up; the message stays in the outbox as dead until the retention deletes it.</summary>
    Failed,

    /// <summary>The public demo kept a copy instead of sending it (<c>EmailRoute.Demo</c>): final like a delivery, and it says nothing about any SMTP server.</summary>
    CapturedInDemo
}

/// <summary>
/// The values of <see cref="EmailEvent.Category"/>. For an attempt the cause that made the organizer's SMTP fail; while its circuit breaker
/// is open the e-mails carry the category that opened it, so a banner shows the real cause and not a count of skipped attempts.
/// </summary>
public static class EmailEventCategories
{
    /// <summary>The server did not answer, refused or dropped the connection.</summary>
    public const string ConnectionFailed = "ConnectionFailed";

    /// <summary>No answer within the time limit.</summary>
    public const string Timeout = "Timeout";

    /// <summary>TLS failed: no STARTTLS offered, an untrusted or wrong certificate, a failed handshake.</summary>
    public const string TlsFailed = "TlsFailed";

    /// <summary>The server refused the login.</summary>
    public const string AuthenticationFailed = "AuthenticationFailed";

    /// <summary>The server answered a command with an error (relaying denied, sender or message refused, a temporary error).</summary>
    public const string ServerRejected = "ServerRejected";

    /// <summary>The server does not speak SMTP the way the client expects.</summary>
    public const string ProtocolError = "ProtocolError";

    /// <summary>The host or the port is not allowed (a private address or an unusual port; the guard against reaching the platform's network).</summary>
    public const string HostNotAllowed = "HostNotAllowed";

    /// <summary>The transport data of the message are unusable (no host, a bad port, a bad sender address).</summary>
    public const string InvalidTransport = "InvalidTransport";

    /// <summary>The password cannot be read: it was encrypted with a key that is gone, or the text is damaged. The organizer enters it again.</summary>
    public const string PasswordUnavailable = "PasswordUnavailable";

    /// <summary>The instance has no <c>MailSecrets:Key</c>, so the password cannot be read at all.</summary>
    public const string SecretsNotConfigured = "SecretsNotConfigured";

    /// <summary>Something else; the log of the API has it.</summary>
    public const string Unknown = "Unknown";

    // Reasons of Failed.

    /// <summary>The server of the recipient refused the address for good.</summary>
    public const string RecipientRejected = "RecipientRejected";

    /// <summary>The server refused the message for good.</summary>
    public const string MessageRejected = "MessageRejected";

    /// <summary>The message itself is unusable (an invalid recipient address, a damaged attachment).</summary>
    public const string InvalidMessage = "InvalidMessage";

    /// <summary>A temporary error kept coming back until the retries were used up.</summary>
    public const string RetriesExhausted = "RetriesExhausted";
}
