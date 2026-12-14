namespace Tabormat.Application.Services.InboundMail;

/// <summary>
/// What is read of an inbound message (D-096): plain data, nothing of MimeKit. Every string is already fit for the database (no NUL,
/// no unpaired surrogate, within the length of its column) and the single-line ones have no control characters. The fields
/// of the <c>InboundEmail</c> row are these, the rest of the row is the delivery (organizer, envelope, verification, routing).
/// </summary>
public sealed record ParsedInboundMail
{
    /// <summary>The <c>Message-ID</c> without brackets; null when there is none or it is not an identifier (<see cref="InboundMessageIds"/>).</summary>
    public string? MessageId { get; init; }

    /// <summary>The identifiers of <c>In-Reply-To</c>, space separated; null when there is none.</summary>
    public string? InReplyTo { get; init; }

    /// <summary>The identifiers of <c>References</c>, space separated, the last ones when there are many; empty when there are none.</summary>
    public string References { get; init; } = string.Empty;

    /// <summary>The identifiers of <c>In-Reply-To</c> for the routing (all of them).</summary>
    public IReadOnlyList<string> InReplyToIds { get; init; } = [];

    /// <summary>The identifiers of <c>References</c> for the routing, the newest first, at most <see cref="InboundMailParser.MaxThreadIds"/>.</summary>
    public IReadOnlyList<string> ReferenceIds { get; init; } = [];

    /// <summary>The address of the first mailbox of <c>From</c> (as the sender wrote it, case kept); empty when the message has none.</summary>
    public string FromAddress { get; init; } = string.Empty;

    public string FromName { get; init; } = string.Empty;

    /// <summary>The recipients of <c>To</c> as <c>Name &lt;address&gt;</c>, comma separated.</summary>
    public string To { get; init; } = string.Empty;

    public string Cc { get; init; } = string.Empty;

    /// <summary>The <c>Reply-To</c> addresses in the same form; null when there is none.</summary>
    public string? ReplyTo { get; init; }

    public string Subject { get; init; } = string.Empty;

    /// <summary>The <c>Date</c> header in UTC; null when it is missing or unreadable.</summary>
    public DateTime? SentDate { get; init; }

    public string TextBody { get; init; } = string.Empty;

    public string HtmlBody { get; init; } = string.Empty;

    /// <summary>The parts that are not the text or HTML body, in the order of <see cref="InboundMimeParts.Enumerate"/>.</summary>
    public IReadOnlyList<ParsedInboundAttachment> Attachments { get; init; } = [];

    /// <summary>The header <c>X-Tabormat-Notification</c> or <c>X-Tabormat-Loop</c> is on the message itself (not on a part or an attached message).</summary>
    public bool HasLoopHeader { get; init; }

    /// <summary>The value of <c>Auto-Submitted</c> (trimmed, as written); null when the header is missing.</summary>
    public string? AutoSubmitted { get; init; }

    /// <summary>The value of <c>Precedence</c> (trimmed, as written); null when the header is missing.</summary>
    public string? Precedence { get; init; }

    /// <summary>The message is a <c>multipart/report</c> (a delivery status notification or another machine report).</summary>
    public bool IsReport { get; init; }
}

/// <summary>An attachment or an inline part of an inbound message (metadata only; the content stays in the raw message).</summary>
/// <param name="PartIndex">The place of the part in <see cref="InboundMimeParts.Enumerate"/>.</param>
/// <param name="FileName">A safe name (<see cref="InboundFileNames"/>).</param>
/// <param name="ContentType">The type without parameters (<c>application/pdf</c>).</param>
/// <param name="Size">The bytes a download delivers (<see cref="InboundMimeParts.DecodedSize"/>).</param>
/// <param name="ContentId">The <c>Content-ID</c> without brackets; null when the part has none.</param>
/// <param name="IsInline">The part is meant to be shown in the text (an image of a signature): it has a <c>Content-ID</c> and is not marked as an attachment.</param>
public sealed record ParsedInboundAttachment(int PartIndex, string FileName, string ContentType, long Size, string? ContentId, bool IsInline);
