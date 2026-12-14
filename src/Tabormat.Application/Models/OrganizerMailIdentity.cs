namespace Tabormat.Application.Models;

/// <summary>
/// The reply side of an e-mail an organizer sends to a parent (D-097): <see cref="ReplyTo"/> is where the parent's reply goes. The sender
/// is not a part of it: it is the sender address of the SMTP server the e-mail goes through (the organizer's own, or the one of the instance).
/// </summary>
public sealed record OrganizerMailIdentity(string? ReplyTo, string? ReplyToName)
{
    /// <summary>
    /// The organizer the e-mail is sent for (null where the e-mail has none): it goes into <see cref="EmailMessage.OrganizerId"/>, and the dispatcher takes the
    /// organizer's own SMTP server from the mail settings when it sends (D-095, D-097).
    /// </summary>
    public Guid? OrganizerId { get; init; }
}
