namespace Tabormat.Domain.Entities;

/// <summary>
/// Výjimka ze stropu účtu (<c>LoginLockout.MaxFailuresPerAccount</c>) pro síť klienta, ze které proběhl reset hesla
/// z e-mailu (<c>LoginLockout.ResetGrantDuration</c>). Vlastník e-mailu se tak z této sítě přihlásí i během
/// distribuovaného útoku, který strop účtu drží plný; zámek sítě (5 pokusů) dál platí. Prošlé řádky maže denní retence.
/// </summary>
public class LoginResetGrant
{
    /// <summary>Klíč přihlašovacího e-mailu (<c>LoginLockout.AccountKey</c>).</summary>
    public string AccountKey { get; set; } = string.Empty;

    /// <summary>Klíč sítě klienta, ze které proběhl reset (<c>ClientNetwork.PartitionKey</c>).</summary>
    public string ClientNetwork { get; set; } = string.Empty;

    /// <summary>Do kdy výjimka platí (UTC, výlučně).</summary>
    public DateTime ExpiresAt { get; set; }
}
