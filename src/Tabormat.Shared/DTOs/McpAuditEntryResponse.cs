using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>
/// One call an AI assistant made of a tool that writes (D-108, D-120), as the user sees it in "Poslední akce AI asistenta": which application, which tool, on what
/// and how it ended. It never holds the arguments of the call or a value of the data.
/// </summary>
public class McpAuditEntryResponse
{
    public Guid Id { get; set; }

    /// <summary>The name of the application as the user saw it when the call was made.</summary>
    public string ClientName { get; set; } = string.Empty;

    /// <summary>The name of the tool (<c>update_camp</c>, <c>send_invoices</c>, …).</summary>
    public string Tool { get; set; } = string.Empty;

    /// <summary>The tool in the words of the user (<c>Upravit akci</c>, <c>Odeslat faktury</c>); null for a tool that does not exist any more, then the page shows <see cref="Tool"/>.</summary>
    public string? ToolTitle { get; set; }

    /// <summary>What the call was about (<c>Camp</c>, <c>Application</c>, <c>Invoice</c>, <c>InboxMessage</c>, …); null where a tool touches no single thing.</summary>
    public string? TargetType { get; set; }

    public Guid? TargetId { get; set; }

    public McpAuditOutcome Outcome { get; set; }

    /// <summary>The status of the service that answered (200, 404, 409, …) or of the refusal (403, 429); null where there is none.</summary>
    public int? StatusCode { get; set; }

    /// <summary>Why the call was refused (<c>scope</c>, <c>role</c>, <c>no_grant</c>, <c>budget</c>, <c>email_budget</c>, <c>bulk_cap</c>, <c>empty_list</c>) or that it only previewed (<c>dry_run</c>); null otherwise.</summary>
    public string? Reason { get; set; }

    /// <summary>How many things the call changed; 0 for a call that failed, was refused or only previewed.</summary>
    public int Affected { get; set; }

    public DateTime CreatedAt { get; set; }
}
