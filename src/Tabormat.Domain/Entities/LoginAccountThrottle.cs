namespace Tabormat.Domain.Entities;

/// <summary>
/// Strop neúspěšných ověření hesla pro jeden přihlašovací e-mail přes všechny sítě v aktuálním okně
/// (<c>LoginLockout.MaxFailuresPerAccount</c>). E-mail nemusí patřit existujícímu účtu, proto řádek nemá vazbu na Users.
/// Reset hesla řádek smaže, prošlé řádky maže denní retence.
/// </summary>
public class LoginAccountThrottle
{
    /// <summary>Klíč přihlašovacího e-mailu (<c>LoginLockout.AccountKey</c>).</summary>
    public string AccountKey { get; set; } = string.Empty;

    /// <summary>Neúspěšná ověření hesla v aktuálním okně (započítá se před ověřením, úspěch svůj pokus vrátí).</summary>
    public int FailureCount { get; set; }

    /// <summary>Začátek okna, ve kterém se pokusy počítají (UTC).</summary>
    public DateTime WindowStart { get; set; }
}
