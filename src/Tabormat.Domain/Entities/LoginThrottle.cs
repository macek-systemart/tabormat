namespace Tabormat.Domain.Entities;

/// <summary>
/// Neúspěšné pokusy o přihlášení k jednomu přihlašovacímu e-mailu z jedné sítě klienta (IPv4 adresa, IPv6 /64)
/// v aktuálním okně a případný zámek přihlášení z této sítě (<c>LoginLockout</c>). E-mail nemusí patřit existujícímu
/// účtu, proto řádek nemá vazbu na Users. Úspěšné přihlášení řádek své sítě smaže, reset hesla řádky všech sítí e-mailu;
/// prošlé řádky maže denní retence.
/// </summary>
public class LoginThrottle
{
    /// <summary>Klíč přihlašovacího e-mailu (<c>LoginLockout.AccountKey</c>).</summary>
    public string AccountKey { get; set; } = string.Empty;

    /// <summary>Klíč sítě klienta (<c>ClientNetwork.PartitionKey</c>).</summary>
    public string ClientNetwork { get; set; } = string.Empty;

    /// <summary>Neúspěšné pokusy v aktuálním okně (započítá se před ověřením hesla, úspěch řádek smaže).</summary>
    public int FailureCount { get; set; }

    /// <summary>Začátek okna, ve kterém se pokusy počítají (UTC).</summary>
    public DateTime WindowStart { get; set; }

    /// <summary>Do kdy je přihlášení k e-mailu z této sítě zablokované (UTC); null = nezamčeno.</summary>
    public DateTime? LockedUntil { get; set; }
}
