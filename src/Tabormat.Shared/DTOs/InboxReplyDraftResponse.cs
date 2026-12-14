using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>
/// A reply to an e-mail of the mailbox that an AI assistant wrote and the organizer has not sent (D-120), shown under the e-mail as "Koncept od AI asistenta". The organizer
/// reads it, edits it and sends it through the ordinary reply (with the signature), or discards it. Plain text, written by the assistant (it may have read a hostile message).
/// </summary>
public class InboxReplyDraftResponse
{
    /// <summary>The text of the draft.</summary>
    public string Body { get; set; } = string.Empty;

    /// <summary>The name of the connected application that wrote it.</summary>
    public string ClientName { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    /// <summary>What the organizer is asked to check before he sends it, counted by the server when the e-mail is read (D-120, third correction round); empty when there is nothing.</summary>
    public List<InboxReplyDraftWarning> Warnings { get; set; } = [];
}
