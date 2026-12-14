using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Tabormat.Infrastructure.Data;

namespace Tabormat.Tests.TestDoubles;

/// <summary>
/// EF InMemory databáze pro testy repozitářů. Seed a ověření jdou přes <see cref="NewContext"/>: čtení ze stejného
/// kontextu by vrátilo trackovanou instanci z identity mapy a test by prošel, i kdyby repozitář nic neuložil.
/// </summary>
public sealed class InMemoryDb : IDisposable
{
    private readonly DbContextOptions<TabormatDbContext> _options = Options($"Tabormat_{Guid.NewGuid()}");

    public InMemoryDb() => Context = NewContext();

    /// <summary>
    /// Nastavení EF InMemory pro <see cref="TabormatDbContext"/>. InMemory nemá transakce: s ignorovaným
    /// <see cref="InMemoryEventId.TransactionIgnoredWarning"/> jsou Begin/Commit/Rollback no-op (rollback nic nevrací),
    /// takže produkční kód transakce používá bez větve pro testy. Každý unit test, který vytváří
    /// <see cref="TabormatDbContext"/> nad InMemory a spouští kód s transakcí, musí použít tohle nastavení.
    /// Co závisí na skutečné transakci nebo SQL zámku (rollback, <c>FOR UPDATE</c>), patří do integračních testů.
    /// </summary>
    public static DbContextOptions<TabormatDbContext> Options(string databaseName) =>
        new DbContextOptionsBuilder<TabormatDbContext>()
            .UseInMemoryDatabase(databaseName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

    /// <summary>Kontext testovaného repozitáře.</summary>
    public TabormatDbContext Context { get; }

    public TabormatDbContext NewContext() => new(_options);

    public async Task SeedAsync(params object[] entities)
    {
        await using var context = NewContext();
        context.AddRange(entities);
        await context.SaveChangesAsync();
    }

    public async Task<T> ReadAsync<T>(Func<TabormatDbContext, Task<T>> query)
    {
        await using var context = NewContext();
        return await query(context);
    }

    public void Dispose() => Context.Dispose();
}
