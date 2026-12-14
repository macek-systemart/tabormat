using System.Globalization;
using Npgsql;

namespace Tabormat.Infrastructure.Backups;

/// <summary>What the backups ask the database itself (over the connection of the application, no tool).</summary>
public interface IBackupDatabase
{
    /// <summary>The version of the server: the text (<c>17.2 (Debian …)</c>) and the major number.</summary>
    Task<PostgresServerVersion> ServerVersionAsync(string connectionString, CancellationToken cancellationToken);

    /// <summary>The newest applied migration (<c>__EFMigrationsHistory</c>); null when the table is missing or empty.</summary>
    Task<string?> LastMigrationAsync(string connectionString, CancellationToken cancellationToken);

    /// <summary>The size of the database in bytes (<c>pg_database_size</c>).</summary>
    Task<long> SizeBytesAsync(string connectionString, CancellationToken cancellationToken);

    /// <summary>What a restore would replace. Fails with <see cref="PostgresException"/> 3D000 when the database does not exist.</summary>
    Task<RestoreTargetState> StateAsync(string connectionString, CancellationToken cancellationToken);

    /// <summary>
    /// Empties the database for a restore: ends the other connections to it (only to this database, never to another one of the server), drops the schema
    /// <c>public</c> with everything in it and creates it again.
    /// </summary>
    Task ClearAsync(string connectionString, CancellationToken cancellationToken);
}

/// <summary>The version of the server of PostgreSQL.</summary>
public sealed record PostgresServerVersion(string Text, int Major);

/// <summary>What is in the database a restore goes to.</summary>
public enum RestoreTargetState
{
    /// <summary>Nothing in the schema <c>public</c>: a new database.</summary>
    Empty,

    /// <summary>The schema of the application without a single account: an instance that started and has not been set up.</summary>
    NoAccounts,

    /// <summary>Accounts, or tables that are not the application's: a restore replaces data, so it needs <c>--force</c>.</summary>
    HasData,
}

public sealed class NpgsqlBackupDatabase : IBackupDatabase
{
    public async Task<PostgresServerVersion> ServerVersionAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(connectionString, cancellationToken);
        await using var command = new NpgsqlCommand("SELECT current_setting('server_version'), current_setting('server_version_num')::int", connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return new PostgresServerVersion(reader.GetString(0), reader.GetInt32(1) / 10000);
    }

    public async Task<string?> LastMigrationAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(connectionString, cancellationToken);
        if (!await HasTableAsync(connection, PostgresToolCommands.MigrationsHistoryTable, cancellationToken))
        {
            return null;
        }

        await using var command = new NpgsqlCommand(
            $"SELECT \"MigrationId\" FROM \"{PostgresToolCommands.MigrationsHistoryTable}\" ORDER BY \"MigrationId\" DESC LIMIT 1", connection);
        return await command.ExecuteScalarAsync(cancellationToken) as string;
    }

    public async Task<long> SizeBytesAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(connectionString, cancellationToken);
        await using var command = new NpgsqlCommand("SELECT pg_database_size(current_database())", connection);
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    public async Task<RestoreTargetState> StateAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(connectionString, cancellationToken);
        await using (var relations = new NpgsqlCommand(
                         "SELECT EXISTS (SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = 'public')", connection))
        {
            if (!(bool)(await relations.ExecuteScalarAsync(cancellationToken))!)
            {
                return RestoreTargetState.Empty;
            }
        }

        if (!await HasTableAsync(connection, "Users", cancellationToken))
        {
            return RestoreTargetState.HasData;
        }

        await using var users = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM \"Users\")", connection);
        return (bool)(await users.ExecuteScalarAsync(cancellationToken))! ? RestoreTargetState.HasData : RestoreTargetState.NoAccounts;
    }

    public async Task ClearAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using (var connection = await OpenAsync(connectionString, cancellationToken))
        {
            await using var command = new NpgsqlCommand(
                """
                SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = current_database() AND pid <> pg_backend_pid();
                DROP SCHEMA public CASCADE;
                CREATE SCHEMA public;
                """,
                connection);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        // The pooled connections of this process to the database were ended by the server.
        await using var pooled = new NpgsqlConnection(connectionString);
        NpgsqlConnection.ClearPool(pooled);
    }

    private static async Task<NpgsqlConnection> OpenAsync(string connectionString, CancellationToken cancellationToken)
    {
        // Never from the pool: a restore ends the connections of the database, a pooled one would be dead.
        var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    private static async Task<bool> HasTableAsync(NpgsqlConnection connection, string table, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT to_regclass(@name) IS NOT NULL", connection);
        command.Parameters.AddWithValue("name", $"public.\"{table}\"");
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }
}
