using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Interfaces;

/// <summary>What the audit keeps of one call of a tool that writes: never the arguments or a value of the data (D-120).</summary>
public sealed record McpAuditRecord(
    Guid UserId,
    Guid? GrantId,
    string Tool,
    string? TargetType,
    Guid? TargetId,
    McpAuditOutcome Outcome,
    int? StatusCode,
    string? Reason,
    int Affected);

/// <summary>
/// The audit of the tools that write (D-108, D-120): one entry per call, kept 180 days, shown to the user whose account the application acted for
/// (<c>GET api/mcp/audit</c>, "Poslední akce AI asistenta"). The MCP server writes to it and nothing in the application changes or deletes an entry.
/// </summary>
public interface IMcpAuditService
{
    /// <summary>
    /// Records a call. A refused call repeated within a minute (same grant, tool and reason) is recorded once, so a client that keeps retrying a refusal cannot fill the table.
    /// The name of the application is read from the grant as it is now and kept in the entry.
    /// </summary>
    Task RecordAsync(McpAuditRecord record, CancellationToken cancellationToken);

    /// <summary>The name of the connected application of the grant as the user saw it when consenting (the snapshot of the grant, D-120), cut to <c>OAuthClient.NameMaxLength</c>; empty when the call has no grant or the grant is gone.</summary>
    Task<string> ClientNameAsync(Guid? grantId, CancellationToken cancellationToken);

    /// <summary>The user's own entries, newest first (only the user's own: the entries of another user are never read).</summary>
    Task<PaginatedResponse<McpAuditEntryResponse>> ListAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken);
}
