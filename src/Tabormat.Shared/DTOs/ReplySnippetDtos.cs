using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

/// <summary>A quick reply of an organizer (D-125): a plain text with variables (<see cref="ReplyVariables"/>) he inserts into an answer, a bulk e-mail or a draft of an assistant.</summary>
public class ReplySnippetResponse
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    public int SortOrder { get; set; }

    /// <summary>The connected AI application that wrote or last changed the text; null where a person wrote it. The list says "vytvořil AI asistent" next to it.</summary>
    public string? AiClientName { get; set; }

    /// <summary>Names in the text that are not a variable of <see cref="ReplyVariables.Names"/>: nobody fills them in, so the editor warns about them.</summary>
    public List<string> UnknownVariables { get; set; } = new();

    /// <summary>
    /// What the text of a reply that an AI application wrote would be warned of in the draft of a reply (a bank account that is not the organizer's, an address that is neither his nor the platform's):
    /// the list and the insertion show it, because the organizer reads a reply only as he inserts it. Empty for a text a person saved (he read it); filled in by the server in a list or a change, not stored.
    /// </summary>
    public List<McpProposalWarning> Warnings { get; set; } = new();

    public DateTime UpdatedAt { get; set; }
}

/// <summary>A reply the platform suggests (<see cref="ReplySnippetDefaults"/>); it becomes the organizer's own with "Přidat".</summary>
public class SuggestedReplySnippetResponse
{
    public string Key { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;
}

/// <summary>The quick replies of an organizer in the order he keeps them, the suggested ones he has not added yet, and how many he may keep.</summary>
public class ReplySnippetListResponse
{
    public List<ReplySnippetResponse> Items { get; set; } = new();

    public List<SuggestedReplySnippetResponse> Suggested { get; set; } = new();

    public int MaxCount { get; set; }
}

public class SaveReplySnippetRequest
{
    [Required]
    [StringLength(100, MinimumLength = 1)]
    public string Name { get; set; } = string.Empty;

    [Required]
    [StringLength(10_000, MinimumLength = 1)]
    public string Body { get; set; } = string.Empty;
}

public class ReorderReplySnippetsRequest
{
    /// <summary>All the quick replies of the organizer, in the new order.</summary>
    [Required]
    public List<Guid> Ids { get; set; } = new();
}

public class RenderReplySnippetRequest
{
    /// <summary>The application the variables are filled in for; without it the text of the reply is returned as it is.</summary>
    public Guid? ApplicationId { get; set; }
}

/// <summary>The text of a quick reply with the variables of one application filled in; a variable nobody fills in is left in it (<see cref="UnknownVariables"/> lists the names that are not variables at all).</summary>
public class RenderedReplySnippetResponse
{
    public string Text { get; set; } = string.Empty;

    public List<string> UnknownVariables { get; set; } = new();
}
