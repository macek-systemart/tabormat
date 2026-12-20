using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Tabormat.Infrastructure.Repositories;

public class UserRepository : IUserRepository
{
    private readonly TabormatDbContext _context;

    public UserRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public async Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return await _context.Users
            .FirstOrDefaultAsync(u => u.Id == id, cancellationToken);
    }

    /// <summary>
    /// Účet podle e-mailu bez ohledu na velikost písmen a okrajové mezery (D-044). Nové účty mají e-mail uložený
    /// normalizovaně, takže běžný případ vyřeší jeden dotaz nad indexem. Účet uložený v jiném zápisu najde druhý dotaz;
    /// víc účtů téže adresy v různém zápisu databáze nepustí (<see cref="Migrations.Initial.UserEmailNormalizedIndex"/>),
    /// pořadí (přesný zápis, normalizovaný zápis, nejstarší účet) je jen pojistka jednoznačné odpovědi.
    /// </summary>
    public async Task<User?> GetByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        var typed = email.Trim();
        var normalized = AccountEmail.Normalize(email);

        var user = await _context.Users
            .Where(u => u.Email == typed || u.Email == normalized)
            .OrderBy(u => u.Email == typed ? 0 : 1)
            .FirstOrDefaultAsync(cancellationToken);
        if (user is not null)
        {
            return user;
        }

        return await _context.Users
            .Where(u => u.Email.Trim().ToLower() == normalized)
            .OrderBy(u => u.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<bool> ExistsByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        var normalized = AccountEmail.Normalize(email);
        return await _context.Users
            .AnyAsync(u => u.Email == normalized || u.Email.Trim().ToLower() == normalized, cancellationToken);
    }

    public async Task<User> AddAsync(User user, CancellationToken cancellationToken = default)
    {
        await _context.Users.AddAsync(user, cancellationToken);
        return user;
    }

    public async Task RemoveExternalLoginsAsync(Guid userId, CancellationToken cancellationToken = default) =>
        _context.ExternalLogins.RemoveRange(await _context.ExternalLogins.Where(l => l.UserId == userId).ToListAsync(cancellationToken));

    public async Task RemovePasskeysAsync(Guid userId, CancellationToken cancellationToken = default) =>
        _context.PasskeyCredentials.RemoveRange(await _context.PasskeyCredentials.Where(c => c.UserId == userId).ToListAsync(cancellationToken));

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
                                           {
                                               SqlState: PostgresErrorCodes.UniqueViolation,
                                               ConstraintName: EmailUniqueIndex or EmailNormalizedUniqueIndex,
                                           })
        {
            throw new DuplicateAccountEmailException(ex);
        }
    }

    /// <summary>Unique e-mail (UserConfiguration) and unique normalized e-mail (migration Initial, D-044).</summary>
    private const string EmailUniqueIndex = "IX_Users_Email";
    private const string EmailNormalizedUniqueIndex = Migrations.Initial.UserEmailNormalizedIndex;
}
