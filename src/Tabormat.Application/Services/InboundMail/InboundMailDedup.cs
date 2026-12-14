using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services.InboundMail;

/// <summary>
/// When a received message is the one the mailbox already has (D-096). <c>Message-ID</c> and <c>From</c> are headers the sender
/// writes, so neither identifies a message unless the sender's domain vouches for it: anybody who knows the identifier of a message
/// (a recipient in Cc) could otherwise send a forgery with it and the same <c>From</c> first and have the real message thrown away
/// as a duplicate. Identical bytes are always the same message (a delivery repeated after a lost <c>250</c>). The same identifier
/// from the same sender is the same message only when both copies are <c>Verified</c> (DMARC aligned with the <c>From</c> domain, so
/// the address cannot be forged); every other copy with that identifier is another message and is stored, because a message
/// thrown away cannot be recovered and a message stored twice only has to be read twice.
/// </summary>
public static class InboundMailDedup
{
    /// <summary>The same address of the sender (the <c>From</c> of the message), the case and the blanks around it aside.</summary>
    public static bool SameSender(string? stored, string? received) =>
        string.Equals((stored ?? string.Empty).Trim(), (received ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether the verification of two copies with one <c>Message-ID</c> and one sender proves that they are one message: only when
    /// both are <c>Verified</c>. Anything else (<c>Unverified</c>: the domain has no DMARC, <c>Unknown</c>: the check could not be
    /// done, <c>Failed</c>) leaves the <c>From</c> of at least one of them forgeable.
    /// </summary>
    public static bool IsProvenSameMessage(SenderVerificationStatus received, SenderVerificationStatus stored) =>
        received == SenderVerificationStatus.Verified && stored == SenderVerificationStatus.Verified;
}
