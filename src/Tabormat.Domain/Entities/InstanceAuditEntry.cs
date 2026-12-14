namespace Tabormat.Domain.Entities;

/// <summary>
/// One action of a person with the instance as a whole (the audit of the instance): a link to download a backup, a download that finished or broke off,
/// a wrong password given for a backup, a start of the deploy hook. Only human actions; a dump before migrations has its file as the record. It never holds
/// a value of the data or a secret: the action, a short detail (a size, a file name of a dump) and the network of the client. Kept
/// <c>DataRetentionService.InstanceAuditRetention</c>; a deleted user leaves the entry without its user.
/// </summary>
public class InstanceAuditEntry
{
    public const int ActionMaxLength = 40;

    public const int DetailMaxLength = 200;

    public const int ClientNetworkMaxLength = 50;

    public Guid Id { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>Who acted; null once the account is deleted.</summary>
    public Guid? UserId { get; set; }

    public User? User { get; set; }

    /// <summary>One of <c>InstanceAuditActions</c> (<c>backup.link</c>, <c>backup.downloaded</c>, …).</summary>
    public string Action { get; set; } = string.Empty;

    public string? Detail { get; set; }

    /// <summary>The network of the client (<c>ClientNetwork.PartitionKey</c>: an IPv4 address or the /64 of an IPv6 one).</summary>
    public string? ClientNetwork { get; set; }
}
