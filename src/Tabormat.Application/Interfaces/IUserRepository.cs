using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

public interface IUserRepository
{
    Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<User?> GetByEmailAsync(string email, CancellationToken cancellationToken = default);
    Task<bool> ExistsByEmailAsync(string email, CancellationToken cancellationToken = default);
    Task<User> AddAsync(User user, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>Marks every external login (Google) of the user for deletion; saved with the next <see cref="SaveChangesAsync"/>.</summary>
    Task RemoveExternalLoginsAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Marks every passkey of the user for deletion; saved with the next <see cref="SaveChangesAsync"/>.</summary>
    Task RemovePasskeysAsync(Guid userId, CancellationToken cancellationToken = default);
}
