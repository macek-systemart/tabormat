namespace Tabormat.Application.Interfaces;

/// <summary>Počítadla neúspěšných přihlášení podle <see cref="Services.LoginLockout"/>.</summary>
public interface ILoginThrottleRepository
{
    /// <summary>
    /// Před ověřením hesla atomicky zarezervuje neúspěšný pokus pro dvojici (e-mail, síť klienta) i pro strop účtu.
    /// Vrátí false (a nic nezapíše), když je síť pro e-mail zamčená nebo je strop účtu vyčerpaný; heslo se pak
    /// neověřuje. Pátý pokus sítě v okně ji zamkne. Síť s platnou výjimkou po resetu (<see cref="GrantAfterResetAsync"/>)
    /// strop účtu neomezuje, pokus se do něj ale započítá. Souběžné požadavky PostgreSQL serializuje, takže limity
    /// nepřekročí.
    /// </summary>
    /// <param name="accountKey">Klíč přihlašovacího e-mailu (<see cref="Services.LoginLockout.AccountKey"/>).</param>
    /// <param name="clientNetwork">Klíč sítě klienta (<see cref="Services.ClientNetwork.PartitionKey"/>).</param>
    /// <param name="now">Aktuální čas v UTC.</param>
    Task<bool> TryReserveFailureAsync(string accountKey, string clientNetwork, DateTime now, CancellationToken cancellationToken = default);

    /// <summary>
    /// Po úspěšném přihlášení vynuluje pokusy a zámek sítě klienta a vrátí zarezervovaný pokus ze stropu účtu
    /// (strop nenuluje). Ostatní sítě nemění.
    /// </summary>
    Task RecordSuccessAsync(string accountKey, string clientNetwork, CancellationToken cancellationToken = default);

    /// <summary>Po resetu hesla smaže pokusy a zámky všech sítí e-mailu i jeho strop účtu.</summary>
    Task ClearAsync(string accountKey, CancellationToken cancellationToken = default);

    /// <summary>
    /// Po resetu hesla vyjme síť, ze které reset proběhl, na <see cref="Services.LoginLockout.ResetGrantDuration"/>
    /// od <paramref name="now"/> ze stropu účtu (zámek sítě dál platí). Další reset z téže sítě výjimku prodlouží.
    /// </summary>
    Task GrantAfterResetAsync(string accountKey, string clientNetwork, DateTime now, CancellationToken cancellationToken = default);
}
