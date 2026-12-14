using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

/// <summary>Ověřovací kódy registrace (D-059). Podmíněné změny běží jako jeden UPDATE, souběžné požadavky se nepředběhnou.</summary>
public interface IEmailVerificationCodeRepository
{
    /// <summary>Kolik kódů účet dostal od <paramref name="since"/> (limit kódů za hodinu).</summary>
    Task<int> CountCreatedSinceAsync(Guid userId, DateTime since, CancellationToken cancellationToken = default);

    /// <summary>Nejnovější nepoužitý a neodvolaný kód účtu (i prošlý nebo vyčerpaný), nebo null.</summary>
    Task<EmailVerificationCode?> GetLatestOpenAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Odvolá všechny nepoužité kódy účtu (přišel nový kód).</summary>
    Task RevokeOpenAsync(Guid userId, DateTime now, CancellationToken cancellationToken = default);

    /// <summary>
    /// Započítá pokus, jen když kód je otevřený, neprošlý a má pokusy v zásobě; false = pokus se nezapočítal (kód
    /// mezitím vyčerpal pokusy, prošel, byl použit nebo odvolán).
    /// </summary>
    Task<bool> TryReserveAttemptAsync(Guid codeId, int maxAttempts, DateTime now, CancellationToken cancellationToken = default);

    /// <summary>Označí kód za použitý, jen když ještě nebyl použit ani odvolán; false = předběhl ho jiný požadavek.</summary>
    Task<bool> TryMarkUsedAsync(Guid codeId, DateTime now, CancellationToken cancellationToken = default);

    Task AddAsync(EmailVerificationCode code, CancellationToken cancellationToken = default);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
