namespace Tabormat.Infrastructure.Backups;

/// <summary>
/// The client tools of PostgreSQL the backups need (<c>pg_dump</c>, <c>pg_restore</c>; <c>postgresql-client-17</c> in the image). The application runs
/// them as processes (<see cref="ProcessPostgresClientTools"/>); the integration tests run the same commands inside the container of PostgreSQL, because the
/// machines of the tests have no client 17.
/// </summary>
public interface IPostgresClientTools
{
    /// <summary>Dumps the database of <paramref name="connectionString"/> to <paramref name="outputPath"/> (<c>pg_dump -Fc</c>).</summary>
    /// <exception cref="PostgresToolException">The tool could not run or ended with an error.</exception>
    Task DumpAsync(string connectionString, string outputPath, CancellationToken cancellationToken);

    /// <summary>Restores <paramref name="dumpPath"/> into the database of <paramref name="connectionString"/> in one transaction.</summary>
    /// <exception cref="PostgresToolException">The tool could not run or ended with an error; the transaction rolled back.</exception>
    Task RestoreAsync(string connectionString, string dumpPath, CancellationToken cancellationToken);

    /// <summary>The migrations a dump holds (the rows of <c>__EFMigrationsHistory</c>), in their order; empty when it has none.</summary>
    /// <exception cref="PostgresToolException">The file is no dump the tool reads.</exception>
    Task<IReadOnlyList<string>> ListMigrationsAsync(string dumpPath, CancellationToken cancellationToken);

    /// <summary>The output of <c>pg_dump --version</c>, e.g. <c>pg_dump (PostgreSQL) 17.7</c>.</summary>
    /// <exception cref="PostgresToolException">The tool could not run.</exception>
    Task<string> DumpVersionAsync(CancellationToken cancellationToken);
}

/// <summary>
/// A tool of PostgreSQL that could not run or ended with an error. <see cref="Exception.Message"/> carries only what may go to a log
/// (<see cref="PostgresToolOutput.ForLog"/>); <see cref="FullOutput"/> is the whole error output, which only the restore prints to its own console.
/// </summary>
public sealed class PostgresToolException : Exception
{
    public PostgresToolException(string tool, int? exitCode, string fullOutput, Exception? inner = null)
        : base(Describe(tool, exitCode, fullOutput), inner)
    {
        Tool = tool;
        ExitCode = exitCode;
        FullOutput = fullOutput;
    }

    public string Tool { get; }

    /// <summary>The exit code of the tool; null when it did not start at all.</summary>
    public int? ExitCode { get; }

    /// <summary>The whole error output of the tool. Never log it: it can quote the data of the children.</summary>
    public string FullOutput { get; }

    private static string Describe(string tool, int? exitCode, string fullOutput)
    {
        var name = Path.GetFileName(tool);
        var logged = PostgresToolOutput.ForLog(fullOutput, tool);
        var head = exitCode is null ? $"Program {name} nejde spustit." : $"{name} skončil s kódem {exitCode}.";
        return logged.Length == 0 ? head : $"{head} {logged}";
    }
}
