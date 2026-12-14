using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Tabormat.Infrastructure.Repositories;

public class LoginThrottleRepository : ILoginThrottleRepository
{
    private readonly TabormatDbContext _context;

    public LoginThrottleRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public async Task<bool> TryReserveFailureAsync(
        string accountKey, string clientNetwork, DateTime now, CancellationToken cancellationToken = default)
    {
        var windowExpiredBefore = now - LoginLockout.FailureWindow;
        var lockedUntil = now + LoginLockout.NetworkLockoutDuration;
        const int maxPerNetwork = LoginLockout.MaxFailuresPerNetwork;
        const int maxPerAccount = LoginLockout.MaxFailuresPerAccount;

        // Obě rezervace v jedné transakci: odmítnutý pokus (zamčená síť nebo vyčerpaný strop účtu) se celý vrátí, takže
        // nic nezapíše. Zamčená síť tak nečerpá strop účtu a nad stropem nevznikají nové řádky sítí. Zámky řádků se
        // berou vždy v pořadí síť → účet, souběžné pokusy se proto nezablokují navzájem.
        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

        // Síť: INSERT … ON CONFLICT DO UPDATE souběžné pokusy téhož klíče serializuje (druhý počká na zámek řádku
        // a podmínku vyhodnotí nad novou verzí), takže z jedné sítě projde za okno nejvýš maxPerNetwork ověření hesla.
        // Zamčený řádek podmínka WHERE neaktualizuje → žádný vrácený řádek = zamčeno. Výrazy v SET vidí původní řádek.
        var network = await _context.Database.SqlQuery<int>($"""
            INSERT INTO "LoginThrottles" AS t ("AccountKey", "ClientNetwork", "FailureCount", "WindowStart", "LockedUntil")
            VALUES ({accountKey}, {clientNetwork}, 1, {now}, CASE WHEN 1 >= {maxPerNetwork} THEN {lockedUntil} END)
            ON CONFLICT ("AccountKey", "ClientNetwork") DO UPDATE SET
                "FailureCount" = CASE WHEN t."WindowStart" <= {windowExpiredBefore} THEN 1 ELSE t."FailureCount" + 1 END,
                "WindowStart" = CASE WHEN t."WindowStart" <= {windowExpiredBefore} THEN {now} ELSE t."WindowStart" END,
                "LockedUntil" = CASE
                    WHEN (CASE WHEN t."WindowStart" <= {windowExpiredBefore} THEN 1 ELSE t."FailureCount" + 1 END) >= {maxPerNetwork}
                    THEN {lockedUntil} END
            WHERE t."LockedUntil" IS NULL OR t."LockedUntil" <= {now}
            RETURNING 1 AS "Value"
            """).ToListAsync(cancellationToken);
        if (network.Count == 0)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return false;
        }

        // Účet (všechny sítě): stejný princip, nad stropem v aktuálním okně se řádek neaktualizuje. Výjimka sítě po resetu
        // hesla strop přeskočí, pokus se ale do stropu započítá, aby úspěch (RecordSuccessAsync) vracel jen svou rezervaci.
        var account = await _context.Database.SqlQuery<int>($"""
            INSERT INTO "LoginAccountThrottles" AS a ("AccountKey", "FailureCount", "WindowStart")
            VALUES ({accountKey}, 1, {now})
            ON CONFLICT ("AccountKey") DO UPDATE SET
                "FailureCount" = CASE WHEN a."WindowStart" <= {windowExpiredBefore} THEN 1 ELSE a."FailureCount" + 1 END,
                "WindowStart" = CASE WHEN a."WindowStart" <= {windowExpiredBefore} THEN {now} ELSE a."WindowStart" END
            WHERE a."WindowStart" <= {windowExpiredBefore} OR a."FailureCount" < {maxPerAccount}
                OR EXISTS (
                    SELECT 1 FROM "LoginResetGrants" g
                    WHERE g."AccountKey" = {accountKey} AND g."ClientNetwork" = {clientNetwork} AND g."ExpiresAt" > {now})
            RETURNING 1 AS "Value"
            """).ToListAsync(cancellationToken);
        if (account.Count == 0)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return false;
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task RecordSuccessAsync(string accountKey, string clientNetwork, CancellationToken cancellationToken = default)
    {
        await _context.LoginThrottles
            .Where(t => t.AccountKey == accountKey && t.ClientNetwork == clientNetwork)
            .ExecuteDeleteAsync(cancellationToken);

        // Úspěch vrátí svůj zarezervovaný pokus: strop tak vyčerpají jen neúspěšná ověření hesla (ne víc lidí
        // přihlašujících se do sdíleného účtu), útočníkovi bez hesla se nic nevrací.
        await _context.LoginAccountThrottles
            .Where(a => a.AccountKey == accountKey && a.FailureCount > 0)
            .ExecuteUpdateAsync(setters => setters.SetProperty(a => a.FailureCount, a => a.FailureCount - 1), cancellationToken);
    }

    public async Task ClearAsync(string accountKey, CancellationToken cancellationToken = default)
    {
        await _context.LoginThrottles
            .Where(t => t.AccountKey == accountKey)
            .ExecuteDeleteAsync(cancellationToken);

        await _context.LoginAccountThrottles
            .Where(a => a.AccountKey == accountKey)
            .ExecuteDeleteAsync(cancellationToken);
    }

    public async Task GrantAfterResetAsync(
        string accountKey, string clientNetwork, DateTime now, CancellationToken cancellationToken = default)
    {
        var expiresAt = now + LoginLockout.ResetGrantDuration;
        await _context.Database.ExecuteSqlAsync($"""
            INSERT INTO "LoginResetGrants" ("AccountKey", "ClientNetwork", "ExpiresAt")
            VALUES ({accountKey}, {clientNetwork}, {expiresAt})
            ON CONFLICT ("AccountKey", "ClientNetwork") DO UPDATE SET "ExpiresAt" = EXCLUDED."ExpiresAt"
            """, cancellationToken);
    }
}
