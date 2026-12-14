using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

/// <summary>A text with variables (<see cref="ReplyVariables"/>) and the application whose parent would get it: the preview of a bulk e-mail (D-125).</summary>
public class BulkEmailPreviewRequest
{
    [Required]
    public Guid ApplicationId { get; set; }

    /// <summary>
    /// The applications the e-mail is for (the selection of the form): the ones of the same parent address as <see cref="ApplicationId"/> are covered by the same e-mail, as they are when it is sent,
    /// so the preview shows the names and the missing items of all of them. Without it the preview is of the one application.
    /// </summary>
    [MaxLength(BulkEmailRecipientsRequest.MaxIds)]
    public List<Guid>? ApplicationIds { get; set; }

    [Required]
    [StringLength(200, MinimumLength = 1)]
    public string Subject { get; set; } = string.Empty;

    [Required]
    [StringLength(5000, MinimumLength = 1)]
    public string Body { get; set; } = string.Empty;
}

/// <summary>The subject and the text the parent of one application would get, as plain text; names of variables that nobody fills in are in <see cref="UnknownVariables"/>.</summary>
public class BulkEmailPreviewResponse
{
    public string Subject { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    public string? ChildName { get; set; }

    public string? GuardianName { get; set; }

    /// <summary>How many applications this one e-mail covers (more than one for siblings of one parent address).</summary>
    public int ApplicationCount { get; set; } = 1;

    public List<string> UnknownVariables { get; set; } = new();
}

/// <summary>The applications whose parents a bulk e-mail is meant for; the answer says who they are and how many parents they are (D-125, D-126).</summary>
public class BulkEmailRecipientsRequest
{
    /// <summary>The most applications one request takes: a bigger event is mailed in the form of the bulk e-mail by a filter, not by a list.</summary>
    public const int MaxIds = 1000;

    [Required]
    [MinLength(1)]
    [MaxLength(MaxIds)]
    public List<Guid> ApplicationIds { get; set; } = new();
}

/// <summary>An application of the selection of a bulk e-mail, as the organizer picks it for the preview: the child and the guardian, and whether a parent address is known to send to.</summary>
public class BulkEmailRecipientResponse
{
    public Guid ApplicationId { get; set; }

    public string? ChildName { get; set; }

    public string? GuardianName { get; set; }

    public bool HasParentEmail { get; set; }
}

/// <summary>The applications of an event among the selected ones, and how many e-mails go out (one per parent address: siblings share one).</summary>
public class BulkEmailRecipientsResponse
{
    public List<BulkEmailRecipientResponse> Items { get; set; } = new();

    /// <summary>The number of e-mails the selection makes: the distinct parent addresses.</summary>
    public int ParentCount { get; set; }
}
