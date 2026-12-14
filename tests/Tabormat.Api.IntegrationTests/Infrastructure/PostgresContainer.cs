using Testcontainers.PostgreSql;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// Jeden PostgreSQL kontejner pro celý běh integračních testů (stejná řada jako produkce: postgres:17).
/// SetUpFixture je v kořenovém namespace testů, takže platí pro všechny. Testy si zakládají vlastní data
/// s unikátními e-maily, takže se navzájem neovlivňují.
/// </summary>
[SetUpFixture]
public sealed class PostgresContainer
{
    private static PostgreSqlContainer? _container;

    public static string ConnectionString =>
        _container?.GetConnectionString() ?? throw new InvalidOperationException("PostgreSQL kontejner neběží.");

    /// <summary>The container itself: the tests of the backups run pg_dump and pg_restore 17 in it (ContainerPostgresClientTools).</summary>
    public static PostgreSqlContainer Container => _container ?? throw new InvalidOperationException("PostgreSQL kontejner neběží.");

    [OneTimeSetUp]
    public async Task StartAsync()
    {
        _container = new PostgreSqlBuilder("postgres:17-alpine")
            .WithDatabase("tabormat")
            .WithUsername("tabormat")
            .WithPassword("tabormat-it")
            .Build();
        await _container.StartAsync();
    }

    [OneTimeTearDown]
    public async Task StopAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }
}
