using DotNet.Testcontainers.Configurations;
using Npgsql;
using Tabormat.Infrastructure.Backups;

namespace Tabormat.Api.IntegrationTests.Infrastructure;

/// <summary>
/// <c>pg_dump</c> and <c>pg_restore</c> 17 of the container of the tests (<see cref="PostgresContainer"/>), with the commands the application builds
/// (<see cref="PostgresToolCommands"/>): the address of the server becomes the one inside the container, the files are copied in and out, the
/// environment of the command (the password) goes to <c>env</c>. So the integration tests need no client of PostgreSQL on the machine.
/// </summary>
public sealed class ContainerPostgresClientTools : IPostgresClientTools
{
    private const string Scratch = "/tmp";

    public async Task DumpAsync(string connectionString, string outputPath, CancellationToken cancellationToken)
    {
        var inside = $"{Scratch}/{Guid.NewGuid():N}.dump";
        var command = PostgresToolCommands.Dump("pg_dump", Inside(connectionString), inside);
        try
        {
            await RunAsync(command, cancellationToken);
            await File.WriteAllBytesAsync(outputPath, await PostgresContainer.Container.ReadFileAsync(inside, cancellationToken), cancellationToken);
        }
        finally
        {
            await PostgresContainer.Container.ExecAsync(["rm", "-f", inside], cancellationToken);
        }
    }

    public async Task RestoreAsync(string connectionString, string dumpPath, CancellationToken cancellationToken)
    {
        var inside = await CopyInAsync(dumpPath, cancellationToken);
        try
        {
            var command = PostgresToolCommands.Restore("pg_restore", Inside(connectionString), dumpPath);
            await RunAsync(command with { Arguments = [.. command.Arguments.SkipLast(1), inside] }, cancellationToken);
        }
        finally
        {
            await PostgresContainer.Container.ExecAsync(["rm", "-f", inside], cancellationToken);
        }
    }

    public async Task<IReadOnlyList<string>> ListMigrationsAsync(string dumpPath, CancellationToken cancellationToken)
    {
        var inside = await CopyInAsync(dumpPath, cancellationToken);
        try
        {
            var command = PostgresToolCommands.ListMigrations("pg_restore", dumpPath);
            return PostgresToolOutput.ParseMigrations(await RunAsync(command with { Arguments = [.. command.Arguments.SkipLast(1), inside] }, cancellationToken));
        }
        finally
        {
            await PostgresContainer.Container.ExecAsync(["rm", "-f", inside], cancellationToken);
        }
    }

    public async Task<string> DumpVersionAsync(CancellationToken cancellationToken) =>
        (await RunAsync(PostgresToolCommands.Version("pg_dump"), cancellationToken)).Trim();

    /// <summary>The table of contents of a dump (<c>pg_restore -l</c>): it reads only a whole dump of the custom format.</summary>
    public async Task<string> ListAsync(string dumpPath, CancellationToken cancellationToken = default)
    {
        var inside = await CopyInAsync(dumpPath, cancellationToken);
        try
        {
            return await RunAsync(new PostgresToolCommand("pg_restore", ["--list", inside], new Dictionary<string, string>()), cancellationToken);
        }
        finally
        {
            await PostgresContainer.Container.ExecAsync(["rm", "-f", inside], cancellationToken);
        }
    }

    /// <summary>The connection the container sees: its own server on 127.0.0.1:5432, the rest (database, user, password) as given.</summary>
    private static string Inside(string connectionString) =>
        new NpgsqlConnectionStringBuilder(connectionString) { Host = "127.0.0.1", Port = 5432 }.ConnectionString;

    private static async Task<string> CopyInAsync(string path, CancellationToken cancellationToken)
    {
        var inside = $"{Scratch}/{Guid.NewGuid():N}.dump";
        await PostgresContainer.Container.CopyAsync(await File.ReadAllBytesAsync(path, cancellationToken), inside, 0, 0,
            UnixFileModes.UserRead | UnixFileModes.UserWrite | UnixFileModes.GroupRead | UnixFileModes.OtherRead, cancellationToken);
        return inside;
    }

    private static async Task<string> RunAsync(PostgresToolCommand command, CancellationToken cancellationToken)
    {
        List<string> exec = ["env", .. command.Environment.Select(pair => $"{pair.Key}={pair.Value}"), command.Tool, .. command.Arguments];
        var result = await PostgresContainer.Container.ExecAsync(exec, cancellationToken);
        if (result.ExitCode != 0)
        {
            throw new PostgresToolException(command.Tool, (int?)result.ExitCode, result.Stderr);
        }

        return result.Stdout;
    }
}
