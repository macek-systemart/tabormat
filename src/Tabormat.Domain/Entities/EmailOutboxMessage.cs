namespace Tabormat.Domain.Entities;

/// <summary>
/// Transactional outbox of e-mails: the API stores a message durably in the main database first, and the background dispatcher sends it
/// directly through an SMTP server (the organizer's own, or the one of the instance) and deletes the row once the server has accepted it.
/// The row is also the idempotence of the sending: a message that is claimed has a lease, so two dispatchers never send the same one at once.
/// </summary>
public class EmailOutboxMessage
{
    public Guid Id { get; set; }

    /// <summary>Stable ID of the message: the delivery events and the e-mail history refer to it.</summary>
    public Guid MessageId { get; set; }

    public int Priority { get; set; }

    /// <summary>The serialized <c>EmailMessage</c> (JSON); the attachments are in the <see cref="AttachmentSet"/>. It holds no SMTP password.</summary>
    public string Payload { get; set; } = string.Empty;

    /// <summary>Attachments of the message, shared with the messages that have the same ones; <c>null</c> = no attachments.</summary>
    public Guid? AttachmentSetId { get; set; }

    public EmailOutboxAttachmentSet? AttachmentSet { get; set; }

    /// <summary>
    /// The organizer the e-mail is sent for (the copy of <c>EmailMessage.OrganizerId</c>, so that the route and the count of the waiting e-mails need no
    /// payload); <c>null</c> = a system e-mail (the registration code, the reset of a password, a notice to the organizer).
    /// </summary>
    public Guid? OrganizerId { get; set; }

    /// <summary>The failed attempts (an attempt turned away by the circuit breaker of the organizer's server is not one).</summary>
    public int AttemptCount { get; set; }

    public DateTime NextAttemptAt { get; set; }

    /// <summary>The category and the kind of the last failure; never a text of an SMTP server.</summary>
    public string? LastError { get; set; }

    /// <summary>
    /// When the dispatcher gave up (an unreadable message, a refused recipient, or the attempts used up); such a message is not sent again and the
    /// retention deletes it after 90 days. It can be revived by clearing it together with <see cref="AttemptCount"/> (else the next failure kills it
    /// at once) and moving <see cref="NextAttemptAt"/>.
    /// </summary>
    public DateTime? DeadAt { get; set; }

    /// <summary>
    /// The e-mail has no way out: no SMTP server of its organizer, none of the instance. It is not sent and no attempt is used up; the dispatcher
    /// releases it when the mail is set up. The retention deletes it as it does a dead one when it is older than 90 days.
    /// </summary>
    public bool AwaitsMailSetup { get; set; }

    /// <summary>The message is claimed by a dispatcher until this time (the lease); a claim that is not finished by then is taken as lost (the process died).</summary>
    public DateTime? LeaseUntil { get; set; }

    /// <summary>Who holds the lease; the outcome of an attempt is written only while the token is still the one of the claim.</summary>
    public Guid? LeaseToken { get; set; }

    public DateTime CreatedAt { get; set; }
}
