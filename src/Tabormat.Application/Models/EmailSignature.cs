namespace Tabormat.Application.Models;

/// <summary>
/// The signature of an e-mail of an organizer to a parent as it is appended (D-107): the sanitized HTML, made of the block of the event (when the e-mail
/// belongs to one and the organizer wants it) and the signature below it. The text part of the e-mail is made from the whole HTML by the e-mail worker.
/// </summary>
public sealed record EmailSignature(string Html)
{
    /// <summary>No signature: an organizer who saved an empty one and has no block of the event to show.</summary>
    public static readonly EmailSignature None = new(string.Empty);
}
