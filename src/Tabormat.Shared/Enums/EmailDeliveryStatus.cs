using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>
/// What the outbox dispatcher reported about an e-mail of the history of an application (D-097, D-095).
/// The report is best effort, so <see cref="Queued"/> can stay forever and is not a problem; <see cref="Unknown"/> is every row from before the
/// reports existed.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<EmailDeliveryStatus>))]
public enum EmailDeliveryStatus
{
    /// <summary>No report and none expected: an e-mail from before the reports existed.</summary>
    Unknown,

    /// <summary>Stored in the outbox, no report yet (also while it waits for the mail to be set up or is tried again).</summary>
    Queued,

    /// <summary>Sent through the SMTP server of the instance.</summary>
    Sent,

    /// <summary>Sent through the organizer's own SMTP server.</summary>
    SentViaOwnSmtp,

    /// <summary>Only rows from before the fallback was removed: the own SMTP server failed and the e-mail went through the SMTP server of the instance. Nothing writes it any more.</summary>
    SentViaFallback,

    /// <summary>Given up (a refused recipient, a damaged message, attempts used up).</summary>
    Failed,

    /// <summary>The public demo sent nothing and kept the e-mail for its page „Odeslaná pošta (ukázka)“.</summary>
    Demo
}
