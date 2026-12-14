using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Tabormat.Infrastructure.Backups;

namespace Tabormat.Infrastructure.Data;

/// <summary>
/// The history of the migrations of a database that may be new. Npgsql does not ask whether the database and the history table exist: it reads the table
/// and catches the error (its migrator too, before it migrates), and EF Core logs the failed connection or command as an error before that. The first
/// start of an instance over an empty database and the reset of a new demo would then log errors over a healthy database, so the history is read only
/// when both exist, and both are made before the migrations.
/// </summary>
public static class MigrationHistory
{
    /// <summary>The migrations in the history of the database; none when the database or its history table does not exist yet. Changes nothing.</summary>
    public static async Task<IReadOnlyList<string>> AppliedAsync(DatabaseFacade database, CancellationToken cancellationToken = default)
    {
        // The check of the database expects the error of a missing one and logs it as a debug message only.
        if (!await database.GetService<IRelationalDatabaseCreator>().ExistsAsync(cancellationToken))
        {
            return [];
        }

        // Unqualified like the query of EF Core, so the table is looked up on the same search path.
        var table = $"\"{PostgresToolCommands.MigrationsHistoryTable}\"";
        if (!await database.SqlQuery<bool>($"SELECT to_regclass({table}) IS NOT NULL AS \"Value\"").SingleAsync(cancellationToken))
        {
            return [];
        }

        return [.. await database.GetAppliedMigrationsAsync(cancellationToken)];
    }

    /// <summary>Applies the pending migrations; the database and its history table are made first (what the migrations would make, just earlier).</summary>
    public static async Task MigrateAsync(DatabaseFacade database, CancellationToken cancellationToken = default)
    {
        var creator = database.GetService<IRelationalDatabaseCreator>();
        if (!await creator.ExistsAsync(cancellationToken))
        {
            await creator.CreateAsync(cancellationToken);
        }

        await database.GetService<IHistoryRepository>().CreateIfNotExistsAsync(cancellationToken);
        await database.MigrateAsync(cancellationToken);
    }
}
