using System.Globalization;
using Npgsql;

namespace Tabormat.Infrastructure.Backups;

/// <summary>
/// One run of a tool of PostgreSQL: the program, its arguments (one item each, never a command line) and the variables of its environment. The password of
/// the database is only ever in <c>PGPASSWORD</c> of the environment of the child, never an argument (arguments are visible to every user of the machine).
/// </summary>
public sealed record PostgresToolCommand(string Tool, IReadOnlyList<string> Arguments, IReadOnlyDictionary<string, string> Environment);

/// <summary>
/// The commands the backups run (<c>pg_dump</c>, <c>pg_restore</c>), built in one place: the application runs them as processes
/// (<see cref="ProcessPostgresClientTools"/>) and the integration tests run the same arguments inside the container of PostgreSQL.
/// </summary>
public static class PostgresToolCommands
{
    /// <summary>The table of the migrations EF Core applied; its rows say which version of the application a dump is from.</summary>
    public const string MigrationsHistoryTable = "__EFMigrationsHistory";

    /// <summary><c>pg_dump</c> of the database of <paramref name="connectionString"/> in the custom format (<c>-Fc</c>, compressed) to <paramref name="outputPath"/>.</summary>
    public static PostgresToolCommand Dump(string tool, string connectionString, string outputPath)
    {
        var (arguments, environment) = Connection(connectionString);
        return new PostgresToolCommand(tool, ["--format=custom", $"--file={outputPath}", .. arguments], environment);
    }

    /// <summary>
    /// <c>pg_restore</c> of <paramref name="dumpPath"/> into the database of <paramref name="connectionString"/>: one transaction that stops at the first
    /// error (nothing half restored), without the owners and the privileges of the source (the user of this instance owns what it creates).
    /// </summary>
    public static PostgresToolCommand Restore(string tool, string connectionString, string dumpPath)
    {
        var (arguments, environment) = Connection(connectionString);
        return new PostgresToolCommand(
            tool,
            ["--no-owner", "--no-privileges", "--exit-on-error", "--single-transaction", .. arguments, dumpPath],
            environment);
    }

    /// <summary>
    /// <c>pg_restore</c> that prints the rows of <see cref="MigrationsHistoryTable"/> of <paramref name="dumpPath"/> to its standard output (a <c>COPY</c>
    /// block, <see cref="PostgresToolOutput.ParseMigrations"/>); it reads only the file, no database.
    /// </summary>
    public static PostgresToolCommand ListMigrations(string tool, string dumpPath) =>
        new(tool, ["--data-only", $"--table={MigrationsHistoryTable}", "--file=-", dumpPath], new Dictionary<string, string>());

    /// <summary><c>--version</c> of the tool, e.g. <c>pg_dump (PostgreSQL) 17.7 (Debian 17.7-3.pgdg13+1)</c>.</summary>
    public static PostgresToolCommand Version(string tool) => new(tool, ["--version"], new Dictionary<string, string>());

    /// <summary>
    /// The connection as the tools of libpq take it: host, port, user and database as arguments, never asking for a password (<c>--no-password</c>, a tool
    /// that waited for a terminal would hang the start), the password, the TLS mode and the timeout of the connection in the environment.
    /// </summary>
    internal static (IReadOnlyList<string> Arguments, IReadOnlyDictionary<string, string> Environment) Connection(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        if (string.IsNullOrWhiteSpace(builder.Host) || string.IsNullOrWhiteSpace(builder.Database))
        {
            throw new InvalidOperationException("Připojení k databázi (ConnectionStrings:tabormatdb) musí uvádět Host a Database.");
        }

        var arguments = new List<string>
        {
            $"--host={builder.Host}",
            $"--port={builder.Port.ToString(CultureInfo.InvariantCulture)}",
        };
        if (!string.IsNullOrWhiteSpace(builder.Username))
        {
            arguments.Add($"--username={builder.Username}");
        }

        arguments.Add($"--dbname={builder.Database}");
        arguments.Add("--no-password");

        var environment = new Dictionary<string, string>
        {
            ["PGSSLMODE"] = SslMode(builder.SslMode),
            // libpq waits at least 2 s; 0 = no limit in both.
            ["PGCONNECT_TIMEOUT"] = (builder.Timeout <= 0 ? 0 : Math.Max(builder.Timeout, 2)).ToString(CultureInfo.InvariantCulture),
        };
        if (!string.IsNullOrEmpty(builder.Password))
        {
            environment["PGPASSWORD"] = builder.Password;
        }

        return (arguments, environment);
    }

    /// <summary>The <c>sslmode</c> of libpq for the TLS mode of Npgsql (the same names, written the libpq way).</summary>
    internal static string SslMode(Npgsql.SslMode mode) => mode switch
    {
        Npgsql.SslMode.Disable => "disable",
        Npgsql.SslMode.Allow => "allow",
        Npgsql.SslMode.Prefer => "prefer",
        Npgsql.SslMode.Require => "require",
        Npgsql.SslMode.VerifyCA => "verify-ca",
        Npgsql.SslMode.VerifyFull => "verify-full",
        _ => "prefer",
    };
}
