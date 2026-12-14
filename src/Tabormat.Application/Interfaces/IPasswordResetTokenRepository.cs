using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

public interface IPasswordResetTokenRepository
{
    Task<List<PasswordResetToken>> GetActiveTokensByUserIdAsync(Guid userId, CancellationToken cancellationToken = default);
    /// <summary>Nepoužitý a nevypršelý token s daným SHA-256 hashem (jeden dotaz přes unikátní index).</summary>
    Task<PasswordResetToken?> GetActiveByTokenHashAsync(string tokenHash, CancellationToken cancellationToken = default);
    Task<PasswordResetToken> AddAsync(PasswordResetToken token, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
