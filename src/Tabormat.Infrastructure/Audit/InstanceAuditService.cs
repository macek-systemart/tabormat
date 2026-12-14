using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;

namespace Tabormat.Infrastructure.Audit;

/// <summary>
/// The audit of the instance in its table (<see cref="InstanceAuditEntry"/>): every call is one entry, saved at once. The action, the detail and the network are
/// cut to the lengths of the table, so a longer text never fails the action it records.
/// </summary>
public sealed class InstanceAuditService(TabormatDbContext db, TimeProvider time) : IInstanceAuditService
{
    public async Task RecordAsync(string action, Guid? userId, string? detail, string? clientNetwork, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(action);

        db.InstanceAuditEntries.Add(new InstanceAuditEntry
        {
            Id = Guid.NewGuid(),
            CreatedAt = time.GetUtcNow().UtcDateTime,
            UserId = userId,
            Action = Truncate(action, InstanceAuditEntry.ActionMaxLength)!,
            Detail = Truncate(detail, InstanceAuditEntry.DetailMaxLength),
            ClientNetwork = Truncate(clientNetwork, InstanceAuditEntry.ClientNetworkMaxLength),
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    private static string? Truncate(string? value, int maxLength) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Length <= maxLength ? value : value[..maxLength];
}
