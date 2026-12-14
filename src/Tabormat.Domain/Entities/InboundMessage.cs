using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

/// <summary>
/// A message downloaded from the mailbox of an organizer and stored as a raw <c>.eml</c> file, waiting to be processed (the processing
/// queue of the inbound mail, D-093, D-100). One message belongs to one organizer. The row is committed with the cursor of the
/// download. Processing turns it into an <see cref="InboundEmail"/>.
/// </summary>
public class InboundMessage
{
    public Guid Id { get; set; }

    public Guid OrganizerId { get; set; }

    public InboundMessageSource Source { get; set; }

    /// <summary>Size of the raw message in bytes.</summary>
    public long Size { get; set; }

    /// <summary>Path of the raw message in the file storage (<c>mail/raw/{yyyy}/{MM}/{guid}.eml</c>).</summary>
    public string RawPath { get; set; } = string.Empty;

    public DateTime ReceivedAt { get; set; }

    public InboundMessageStatus Status { get; set; } = InboundMessageStatus.Received;

    /// <summary>How many times the processor tried the message.</summary>
    public int Attempts { get; set; }

    /// <summary>When the processor started its last attempt (a stuck <see cref="InboundMessageStatus.Processing"/> is told by it).</summary>
    public DateTime? LastAttemptAt { get; set; }

    /// <summary>A short category of the last failure (never the content of the message or an address).</summary>
    public string? LastError { get; set; }

    public DateTime? ProcessedAt { get; set; }

    public Organizer Organizer { get; set; } = null!;

    /// <summary>The result of the processing; null until the message is processed (and for duplicates and dropped messages).</summary>
    public InboundEmail? Email { get; set; }
}
