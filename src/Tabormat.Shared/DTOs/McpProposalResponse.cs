using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>
/// A change an AI assistant proposed (D-123), as the user sees it in "Návrhy od AI asistenta": what it is about, the difference against the present state field by field, the warnings of the
/// guard. A proposal changes nothing until the user clicks "Použít"; the texts here are what the assistant wrote and are never e-mailed.
/// </summary>
public class McpProposalResponse
{
    public Guid Id { get; set; }

    /// <summary>The code of the kind (<c>camp_parent_info</c>, <c>camp_update</c>, <c>bulk_email</c>, …).</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>The kind in the words of the user (<c>Informace pro rodiče</c>).</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>The name of the application as the user saw it when the proposal was made.</summary>
    public string ClientName { get; set; } = string.Empty;

    /// <summary>What the proposal is about (<c>Camp</c>, <c>Invoice</c>, <c>Organizer</c>); null where it creates something new.</summary>
    public string? TargetType { get; set; }

    public Guid? TargetId { get; set; }

    /// <summary>The name of the target (the event, the invoice number) in the words of the user; null where there is none.</summary>
    public string? TargetName { get; set; }

    public McpProposalStatus Status { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? DecidedAt { get; set; }

    /// <summary>The proposal was applied when it was made, with no click, because the owner turned the automatic use of proposals on (status Applied).</summary>
    public bool AppliedAutomatically { get; set; }

    /// <summary>The fields the proposal sets: the present value and the proposed one.</summary>
    public List<McpProposalChange> Changes { get; set; } = [];

    /// <summary>What the guard found in the proposed texts (a link, an account, a character nobody sees); never hides a proposal.</summary>
    public List<McpProposalWarning> Warnings { get; set; } = [];

    /// <summary>The target changed since the assistant made the proposal: "Použít" then asks for a new confirmation (<see cref="ApplyMcpProposalRequest.ConfirmChanged"/>).</summary>
    public bool ChangedSinceProposal { get; set; }

    /// <summary>The page of the application where the target is (a path of the front end); null where there is none.</summary>
    public string? Link { get; set; }

    /// <summary>For a draft of a bulk e-mail: how many recipients the selection reaches now; null for the other kinds.</summary>
    public int? RecipientCount { get; set; }
}

/// <summary>One field of a proposal.</summary>
public class McpProposalChange
{
    /// <summary>The name of the field as the assistant sent it (<c>description</c>, <c>price</c>).</summary>
    public string Field { get; set; } = string.Empty;

    /// <summary>The field in the words of the user.</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>The present value; null where the field is empty now.</summary>
    public string? Before { get; set; }

    /// <summary>The proposed value; null where the proposal empties the field. For an HTML field it is already cleaned the way the recipient will read it.</summary>
    public string? After { get; set; }

    /// <summary>The values are HTML (the page shows them in a frame, as the parent reads them) and not text.</summary>
    public bool IsHtml { get; set; }

    /// <summary>For a field that is a list of applications (the recipients of a draft of a bulk e-mail): their ids, so the page can open the form with them; null for every other field.</summary>
    public List<Guid>? Ids { get; set; }
}

/// <summary>A finding of the guard about a proposed text.</summary>
public class McpProposalWarning
{
    /// <summary>A code the front end can key on (<c>hidden_character</c>, <c>foreign_account</c>, <c>foreign_link</c>, <c>signed_link</c>, <c>birth_number</c>, <c>styling</c>, <c>unknown_variable</c>, <c>html_in_text_mode</c>).</summary>
    public string Code { get; set; } = string.Empty;

    public string Message { get; set; } = string.Empty;

    /// <summary>The field the finding belongs to; null where it belongs to the proposal as a whole.</summary>
    public string? Field { get; set; }
}

/// <summary>The decision of the user to use a proposal.</summary>
public class ApplyMcpProposalRequest
{
    /// <summary>The user saw that the target changed since the proposal was made and uses it anyway; without it such a proposal is refused with 409.</summary>
    public bool ConfirmChanged { get; set; }
}

/// <summary>What using a proposal made.</summary>
public class ApplyMcpProposalResponse
{
    public Guid Id { get; set; }

    /// <summary>The page of the application where the result is (the new event, the changed page); null where there is none.</summary>
    public string? Link { get; set; }

    /// <summary>For a proposal that creates a thing: its id.</summary>
    public Guid? CreatedId { get; set; }
}
