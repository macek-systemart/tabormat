using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

/// <summary>
/// One call of a tool that writes (D-108, D-120): who, through which connected application, which tool, on what and how it ended. It never holds the arguments of the
/// call or any value of the data (the data of the user are what the log and the audit must not copy): the target is its type and id, the effect a count.
/// <para>
/// There is no foreign key to the grant or to the client: a revoked grant is purged after 30 days and an idle client after 180, while an entry lives 180 days, so the
/// name of the application is kept in the entry as it was when the call was made (a client may later rename itself). A deleted user takes the entries along.
/// </para>
/// </summary>
public class McpAuditEntry
{
    public const int ToolMaxLength = 100;

    public const int TargetTypeMaxLength = 40;

    public const int ReasonMaxLength = 40;

    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public User User { get; set; } = null!;

    /// <summary>The grant the call was made under (no foreign key, see the class); null where the call had none.</summary>
    public Guid? GrantId { get; set; }

    /// <summary>The name of the connected application as the user saw it when the call was made (<see cref="OAuthClient.NameMaxLength"/> characters at most).</summary>
    public string ClientName { get; set; } = string.Empty;

    public string Tool { get; set; } = string.Empty;

    /// <summary>What the call was about (<c>Camp</c>, <c>Application</c>, <c>Invoice</c>, <c>InboxMessage</c>, …); null where a tool touches no single thing.</summary>
    public string? TargetType { get; set; }

    public Guid? TargetId { get; set; }

    public McpAuditOutcome Outcome { get; set; }

    /// <summary>The HTTP-like status of the service that answered (200, 404, 409, …) or of the refusal (403, 429); null where there is none.</summary>
    public int? StatusCode { get; set; }

    /// <summary>Why a refused call was refused: <c>scope</c>, <c>role</c>, <c>budget</c>, <c>email_budget</c>, <c>bulk_cap</c>; null otherwise.</summary>
    public string? Reason { get; set; }

    /// <summary>How many things the call changed (the applications of a bulk action, the messages deleted); 0 for a call that failed or was refused.</summary>
    public int Affected { get; set; }

    public DateTime CreatedAt { get; set; }
}
