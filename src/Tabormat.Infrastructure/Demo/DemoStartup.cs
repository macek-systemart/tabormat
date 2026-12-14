using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Infrastructure.Data;

namespace Tabormat.Infrastructure.Demo;

/// <summary>
/// The start of a demo instance, after the migrations: an empty database gets the demo data, a database with an account outside
/// <see cref="DemoAccounts.Domain"/> stops the start (a demo switched on over real data would publish it). Outside a demo, an account of the demo that still
/// signs in with the published password stops the start (a demo switched off over its own database would leave anybody signing in to it).
/// </summary>
public static class DemoStartup
{
    public const string ForeignDataError =
        "Demo__Enabled je zapnuté, ale databáze obsahuje účty mimo doménu " + DemoAccounts.Domain + ". Ukázka smí běžet jen nad vlastní " +
        "databází s ukázkovými účty: vypněte Demo__Enabled, nebo ji spusťte nad prázdnou databází.";

    public const string DemoDataError =
        "Demo__Enabled je vypnuté, ale databáze obsahuje ukázkové účty dema (doména " + DemoAccounts.Domain + ") se zveřejněným heslem: " +
        "kdokoli by se k nim přihlásil. Instance nad databází dema nesmí běžet naostro: databázi smažte (v krabici `docker compose down -v`) " +
        "a začněte znovu průvodcem /setup, nebo zapněte Demo__Enabled zpět.";

    public static async Task EnsureAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        if (!services.GetRequiredService<IDemoMode>().IsEnabled)
        {
            if (await HasPublishedSignInAsync(services, cancellationToken))
            {
                throw new InvalidOperationException(DemoDataError);
            }

            return;
        }

        var db = services.GetRequiredService<TabormatDbContext>();
        var (users, foreign) = await CountUsersAsync(db, cancellationToken);
        if (foreign > 0)
        {
            throw new InvalidOperationException(ForeignDataError);
        }

        // A seed that failed half way leaves its accounts, and the next start does not seed again: the command demo-reset starts over.
        if (users == 0)
        {
            await services.GetRequiredService<DemoSeeder>().SeedAsync(cancellationToken);
        }
    }

    /// <summary>
    /// Whether an account of the demo domain still signs in with <see cref="DemoAccounts.Password"/>: verified, not deleted, its hash takes the published
    /// password. An unverified registration of such an address (anybody can make one, nobody can verify it) is no sign-in and does not count. The seed gives
    /// all its accounts one hash, so each distinct hash is checked once.
    /// </summary>
    private static async Task<bool> HasPublishedSignInAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<TabormatDbContext>();
        var suffix = "@" + DemoAccounts.Domain;
        var hashes = await db.Users.AsNoTracking()
            .Where(u => u.DeletedAt == null && u.EmailVerifiedAt != null && u.Email.EndsWith(suffix))
            .Select(u => u.PasswordHash)
            .Distinct()
            .ToListAsync(cancellationToken);
        if (hashes.Count == 0)
        {
            return false;
        }

        var hasher = services.GetRequiredService<IPasswordHasher>();
        return hashes.Any(hash => hasher.VerifyPassword(DemoAccounts.Password, hash));
    }

    /// <summary>All accounts, the deleted and the anonymized ones too, and how many of them are outside the demo domain.</summary>
    internal static async Task<(int Users, int Foreign)> CountUsersAsync(TabormatDbContext db, CancellationToken cancellationToken)
    {
        var emails = await db.Users.IgnoreQueryFilters().AsNoTracking().Select(u => u.Email).ToListAsync(cancellationToken);
        return (emails.Count, emails.Count(email => !DemoAccounts.IsDemoEmail(email)));
    }
}
