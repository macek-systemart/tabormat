namespace Tabormat.Application.Interfaces;

/// <summary>What the notification about a download of the organizer's own mailbox that the platform switched off came to (B-265, D-103).</summary>
public enum MailboxDisabledNotificationOutcome
{
    /// <summary>The e-mail to the contact address of the organizer went to the outbox.</summary>
    Sent,

    /// <summary>The organizer is not there or has no usable contact address (an address of the reserved domain .invalid cannot be delivered).</summary>
    NoRecipient,

    /// <summary>The outbox did not take the e-mail (the notification is not repeated: the banner in the settings of the mail says the same).</summary>
    NotQueued
}

/// <summary>
/// The notification to the organizer that the platform stopped downloading mail from his own mailbox after the tenth failure in a row (B-265, D-103,
/// D-100 point 10): an account e-mail from the platform to his contact address with the kind of the failure and the way to the settings of the mail.
/// It says nothing of the organizer's server, user name, password or of what the server answered: the category of the failure is all there is.
/// </summary>
public interface IMailboxDisabledNotificationService
{
    /// <summary>
    /// Notifies the organizer about the download of his mailbox that was switched off because of <paramref name="failureCategory"/>. It is operational
    /// (the switch for the notifications about new mail does not apply) and a courtesy: the caller must not let it fail what it is doing. The caller
    /// calls it once, for the change of the state, never for the next attempt of a mailbox that is off already.
    /// </summary>
    Task<MailboxDisabledNotificationOutcome> NotifyDisabledAsync(Guid organizerId, string? failureCategory, CancellationToken cancellationToken = default);
}
