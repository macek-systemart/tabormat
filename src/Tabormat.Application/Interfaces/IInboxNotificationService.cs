using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

/// <summary>What the notification about a new e-mail of the mailbox came to (E3a, D-098).</summary>
public enum InboxNotificationOutcome
{
    /// <summary>The e-mail to the contact address of the organizer went to the outbox.</summary>
    Sent,

    /// <summary>The e-mail was written by a machine (<see cref="InboundEmail.IsAutomatic"/>): never a reason to write to anybody.</summary>
    Automatic,

    /// <summary>The organizer switched the notifications off (<see cref="OrganizerMailSettings.NotifyOnNewMail"/>).</summary>
    Disabled,

    /// <summary>The organizer was notified less than <see cref="Services.InboxNotificationService.MinInterval"/> ago.</summary>
    Throttled,

    /// <summary>The organizer is not there or has no usable contact address.</summary>
    NoRecipient,

    /// <summary>The outbox did not take the e-mail; the claim of the interval was given back, so the next message tries again.</summary>
    NotQueued
}

/// <summary>
/// The notification to the organizer that his mailbox has new mail (E3a, D-098): an account e-mail from the platform to his contact address,
/// without anything of the message (a subject or an address would travel through the mail provider of the organizer), with the number of unread
/// messages and links to the mailbox and to the settings that switch it off.
/// </summary>
public interface IInboxNotificationService
{
    /// <summary>
    /// Notifies the organizer of the mailbox about <paramref name="email"/> (already stored). It is a courtesy: the caller must not let it fail
    /// what it is doing. At most one notification per organizer per <see cref="Services.InboxNotificationService.MinInterval"/>; the interval is
    /// claimed by one conditional update, so two API instances never send two.
    /// </summary>
    Task<InboxNotificationOutcome> NotifyNewMailAsync(InboundEmail email, CancellationToken cancellationToken = default);
}
