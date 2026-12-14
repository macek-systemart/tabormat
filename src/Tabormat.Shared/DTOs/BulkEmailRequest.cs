using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

public class BulkEmailRequest
{
    public List<Guid>? ApplicationIds { get; set; }

    public string? StatusFilter { get; set; }

    [Required]
    [StringLength(200, MinimumLength = 1)]
    public string Subject { get; set; } = string.Empty;

    [Required]
    [StringLength(5000, MinimumLength = 1)]
    public string Body { get; set; } = string.Empty;

    public Guid? TemplateId { get; set; }

    public bool? IsPaidFilter { get; set; }

    /// <summary>
    /// The draft of an AI assistant this e-mail is the sending of (D-126): the person read the text, edited it and sent it, and that closes the draft. A draft that is not the caller's, is
    /// not a draft of a bulk e-mail of this event or was decided already is refused and nothing is sent.
    /// </summary>
    public Guid? ProposalId { get; set; }
}
