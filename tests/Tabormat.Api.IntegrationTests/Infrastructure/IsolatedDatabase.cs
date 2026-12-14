using Npgsql;

namespace Tabormat.Api.IntegrationTests.Infrastructure;

/// <summary>
/// An empty database of its own on the PostgreSQL of the tests, for a state the shared database cannot have (no organization, exactly one organization).
/// It is created by the migrations of the first host given its <see cref="ConnectionString"/> (<c>ConnectionStrings:tabormatdb</c>); several hosts may share
/// it, e.g. a host that starts again on the database of another one. <see cref="DisposeAsync"/> drops it: dispose the hosts first.
/// </summary>
public sealed class IsolatedDatabase : IAsyncDisposable
{
    /// <param name="prefix">The start of the name of the database, so a leftover one says which tests made it.</param>
    public IsolatedDatabase(string prefix = "isolated")
    {
        Name = $"{prefix}_{Guid.NewGuid():N}";
    }

    public string Name { get; }

    public string ConnectionString => new NpgsqlConnectionStringBuilder(PostgresContainer.ConnectionString) { Database = Name }.ConnectionString;

    /// <summary>The configuration of a host on this database (<c>ConnectionStrings:tabormatdb</c>).</summary>
    public KeyValuePair<string, string?> Setting => new("ConnectionStrings:tabormatdb", ConnectionString);

    /// <summary>Drops the database, whoever is still connected (the pools of the process are cleared first).</summary>
    public async ValueTask DisposeAsync()
    {
        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(PostgresContainer.ConnectionString);
        await admin.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{Name}\" WITH (FORCE)", admin);
        await drop.ExecuteNonQueryAsync();
    }
}
