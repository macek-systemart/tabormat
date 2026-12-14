using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

public interface IRefreshTokenRepository
{
    Task<RefreshToken?> GetByTokenHashAsync(string tokenHash, CancellationToken cancellationToken = default);
    Task<List<RefreshToken>> GetActiveTokensByUserIdAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<RefreshToken> AddAsync(RefreshToken token, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Odvolá token jen tehdy, když je pořád aktivní (<c>UPDATE … WHERE RevokedAt IS NULL</c>), a vrátí, zda ho odvolalo
    /// právě toto volání. Souběžné rotace téhož tokenu tak uspěje nejvýš jedna; sledovanou entitu nemění.
    /// </summary>
    Task<bool> TryRevokeAsync(Guid tokenId, DateTime now, CancellationToken cancellationToken = default);

    /// <summary>Odvolá všechny dosud aktivní tokeny relace (rodiny); vrátí jejich počet.</summary>
    Task<int> RevokeFamilyAsync(Guid familyId, DateTime now, CancellationToken cancellationToken = default);

    /// <summary>
    /// Spustí <paramref name="action"/> v transakci: potvrdí ji, když akce vrátí true, jinak ji vrátí zpět.
    /// Rotace tak odvolá starý token a uloží nový atomicky (druhý souběžný pokus počká na potvrzení prvního).
    /// </summary>
    Task<bool> TryExecuteInTransactionAsync(Func<CancellationToken, Task<bool>> action, CancellationToken cancellationToken = default);
}
