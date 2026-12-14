namespace Tabormat.Domain.Entities;

/// <summary>
/// A message of a POP3 mailbox the platform has seen (E5, D-100): downloaded and stored, left out for its size, or there when the mailbox was enabled.
/// POP3 has no number that stays, only the UIDL the server gives each message; the next round takes the messages whose UIDL is not here.
/// </summary>
public class OrganizerMailboxSeenUid
{
    /// <summary>The longest UIDL that is kept (RFC 1939 says 70 characters; a server that writes more is no POP3 server of ours).</summary>
    public const int UidlMaxLength = 255;

    public Guid MailboxId { get; set; }

    public string Uidl { get; set; } = string.Empty;

    public DateTime SeenAt { get; set; }

    /// <summary>
    /// Since when the server's listing has lacked this UIDL, in every round since; null while it is listed. A UIDL is forgotten only after the server
    /// has not listed it for <c>Pop3ForgetAfter</c>: a short or empty listing (a server that misbehaves for a moment) must not make the platform
    /// forget what it has seen, or the messages would be stored again (twice as long for a listing far shorter than what is known).
    /// </summary>
    public DateTime? MissingSince { get; set; }

    public OrganizerMailbox Mailbox { get; set; } = null!;
}
