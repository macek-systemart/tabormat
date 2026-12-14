using Microsoft.EntityFrameworkCore;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.OAuth;

/// <summary>The audit of the tools of the MCP server that write (D-108, D-120), see <see cref="IMcpAuditService"/>.</summary>
public sealed class McpAuditService(TabormatDbContext db, TimeProvider time) : IMcpAuditService
{
    /// <summary>A refused call of the same grant, tool and reason is not recorded again within this time.</summary>
    public static readonly TimeSpan RejectedDedupeWindow = TimeSpan.FromMinutes(1);

    public const int MaxPageSize = 50;

    /// <summary>The last page a caller may ask for: an <c>int.MaxValue</c> page would overflow the offset (A8); the audit is kept for half a year, so nobody reaches this one.</summary>
    public const int MaxPage = 100_000;

    public async Task RecordAsync(McpAuditRecord record, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow().UtcDateTime;

        if (record.Outcome == McpAuditOutcome.Rejected)
        {
            var since = now - RejectedDedupeWindow;
            var repeated = await db.McpAuditEntries.AsNoTracking().AnyAsync(e => e.UserId == record.UserId && e.GrantId == record.GrantId && e.Tool == record.Tool
                && e.Outcome == McpAuditOutcome.Rejected && e.Reason == record.Reason && e.CreatedAt > since, cancellationToken);
            if (repeated)
            {
                return;
            }
        }

        db.McpAuditEntries.Add(new McpAuditEntry
        {
            Id = Guid.NewGuid(),
            UserId = record.UserId,
            GrantId = record.GrantId,
            ClientName = await ClientNameAsync(record.GrantId, cancellationToken),
            Tool = Truncate(record.Tool, McpAuditEntry.ToolMaxLength),
            TargetType = record.TargetType is null ? null : Truncate(record.TargetType, McpAuditEntry.TargetTypeMaxLength),
            TargetId = record.TargetId,
            Outcome = record.Outcome,
            StatusCode = record.StatusCode,
            Reason = record.Reason is null ? null : Truncate(record.Reason, McpAuditEntry.ReasonMaxLength),
            Affected = Math.Max(0, record.Affected),
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    // The name is the one of the consent kept in the grant (a client may rename itself later, the user approved the old name); a grant that is gone leaves it empty.
    public async Task<string> ClientNameAsync(Guid? grantId, CancellationToken cancellationToken)
    {
        if (grantId is not { } id)
        {
            return string.Empty;
        }

        var name = await db.McpGrants.AsNoTracking().Where(g => g.Id == id).Select(g => g.ClientName).FirstOrDefaultAsync(cancellationToken) ?? string.Empty;
        return Truncate(name, OAuthClient.NameMaxLength);
    }

    public async Task<PaginatedResponse<McpAuditEntryResponse>> ListAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken)
    {
        page = Math.Clamp(page, 1, MaxPage);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

        var query = db.McpAuditEntries.AsNoTracking().Where(e => e.UserId == userId);
        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(e => new McpAuditEntryResponse
            {
                Id = e.Id,
                ClientName = e.ClientName,
                Tool = e.Tool,
                TargetType = e.TargetType,
                TargetId = e.TargetId,
                Outcome = e.Outcome,
                StatusCode = e.StatusCode,
                Reason = e.Reason,
                Affected = e.Affected,
                CreatedAt = e.CreatedAt,
            })
            .ToListAsync(cancellationToken);

        return new PaginatedResponse<McpAuditEntryResponse> { Items = items, Page = page, PageSize = pageSize, TotalCount = total };
    }

    private static string Truncate(string value, int maxLength) => value.Length <= maxLength ? value : value[..maxLength];
}
