using Tabormat.Frontend.ApiClient;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>
/// The calls of the tab of the AI assistant (D-108): <c>GET api/mcp/grants</c> answers <see cref="Grants"/> (or throws <see cref="ListException"/>),
/// <c>DELETE api/mcp/grants/{id}</c> records the id and removes the grant (or throws <see cref="DisconnectException"/>), and <c>GET api/mcp/audit</c> answers the
/// page of <see cref="Audit"/> that was asked for, newest first as the server keeps them (or throws <see cref="AuditException"/>).
/// </summary>
public class FakeGrantsApiClient : FakeTabormatApiClientBase
{
    public List<McpGrantResponse> Grants { get; } = [];

    public Exception? ListException { get; set; }

    public Exception? DisconnectException { get; set; }

    public int ListCalls { get; private set; }

    public List<Guid> Disconnected { get; } = [];

    /// <summary>The entries of the audit, in the order the server answers them: the newest first, so a test adds the newest one first.</summary>
    public List<McpAuditEntryResponse> Audit { get; } = [];

    public Exception? AuditException { get; set; }

    public int AuditCalls { get; private set; }

    public int? AuditPage { get; private set; }

    public int? AuditPageSize { get; private set; }

    /// <summary>While set and not completed, the audit call stays pending (the loading state).</summary>
    public TaskCompletionSource? AuditGate { get; set; }

    /// <summary>An entry of the audit: a done call of <c>update_camp</c> by Claude, unless said otherwise.</summary>
    public McpAuditEntryResponse AddAuditEntry(
        string tool = "update_camp_custom_field", string? toolTitle = "Upravit vlastní pole", McpAuditOutcome outcome = McpAuditOutcome.Ok, string clientName = "Claude",
        DateTime? createdAt = null, string? reason = null, int affected = 1)
    {
        var entry = new McpAuditEntryResponse
        {
            Id = Guid.NewGuid(),
            ClientName = clientName,
            Tool = tool,
            ToolTitle = toolTitle,
            Outcome = outcome,
            StatusCode = outcome == McpAuditOutcome.Ok ? 200 : 403,
            Reason = reason,
            Affected = outcome == McpAuditOutcome.Ok && reason != "dry_run" ? affected : 0,
            CreatedAt = createdAt ?? new DateTime(2026, 12, 5, 12, 5, 0, DateTimeKind.Utc),
        };
        Audit.Add(entry);
        return entry;
    }

    /// <summary>
    /// A grant of a client that registered itself and whose code goes to this computer, unless said otherwise; it ends 180 days after <paramref name="createdAt"/>
    /// unless <paramref name="validUntil"/> says when. <paramref name="clientIdHost"/> makes it a client known by a metadata document at that host.
    /// </summary>
    public McpGrantResponse AddGrant(
        string name = "Claude Code", McpAccess access = McpAccess.Read, DateTime? createdAt = null, DateTime? lastUsedAt = null,
        bool verified = false, string? clientIdHost = null, string[]? returnHosts = null, DateTime? validUntil = null)
    {
        var created = createdAt ?? new DateTime(2026, 12, 1, 9, 30, 0, DateTimeKind.Utc);
        var grant = new McpGrantResponse
        {
            Id = Guid.NewGuid(),
            ClientName = name,
            Source = clientIdHost is null ? OAuthClientSource.Dcr : OAuthClientSource.Cimd,
            Access = access,
            VerifiedVendor = verified,
            ClientIdHost = clientIdHost,
            ReturnHosts = [.. returnHosts ?? ["127.0.0.1"]],
            CreatedAt = created,
            ValidUntil = validUntil ?? created.AddDays(180),
            LastUsedAt = lastUsedAt,
        };
        Grants.Add(grant);
        return grant;
    }

    /// <summary>While set and not completed, the list call stays pending (the loading state).</summary>
    public TaskCompletionSource? ListGate { get; set; }

    /// <summary>The proposals of AI assistants that wait (D-123): the page of the assistant lists them above the guide; none by default.</summary>
    public List<McpProposalResponse> Proposals { get; } = [];

    public override Task<ICollection<McpProposalResponse>> ListMcpProposalsAsync(McpProposalStatus? status = null, string kind = null!, Guid? targetId = null, CancellationToken cancellationToken = default) =>
        Task.FromResult<ICollection<McpProposalResponse>>(Proposals.ToList());

    public override async Task<ICollection<McpGrantResponse>> ListMcpGrantsAsync(CancellationToken cancellationToken = default)
    {
        ListCalls++;
        if (ListGate is not null)
        {
            await ListGate.Task;
        }

        return ListException is null ? Grants.ToList() : throw ListException;
    }

    public override async Task<PaginatedResponseOfMcpAuditEntryResponse> ListMcpAuditEntriesAsync(int? page = null, int? pageSize = null, CancellationToken cancellationToken = default)
    {
        AuditCalls++;
        AuditPage = page;
        AuditPageSize = pageSize;
        if (AuditGate is not null)
        {
            await AuditGate.Task;
        }

        if (AuditException is not null)
        {
            throw AuditException;
        }

        var number = page ?? 1;
        var size = pageSize ?? 20;
        return new PaginatedResponseOfMcpAuditEntryResponse
        {
            Items = Audit.Skip((number - 1) * size).Take(size).ToList(),
            Page = number,
            PageSize = size,
            TotalCount = Audit.Count,
        };
    }

    public override Task DisconnectMcpGrantAsync(Guid grantId, CancellationToken cancellationToken = default)
    {
        Disconnected.Add(grantId);
        if (DisconnectException is not null)
        {
            return Task.FromException(DisconnectException);
        }

        Grants.RemoveAll(g => g.Id == grantId);
        return Task.CompletedTask;
    }
}
