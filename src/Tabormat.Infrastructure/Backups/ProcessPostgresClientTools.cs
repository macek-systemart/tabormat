using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tabormat.Application.Settings;

namespace Tabormat.Infrastructure.Backups;

/// <summary>
/// <c>pg_dump</c> and <c>pg_restore</c> as child processes (<c>Backups:PgDumpPath</c>, <c>Backups:PgRestorePath</c>; the image has
/// <c>postgresql-client-17</c>). The arguments go one by one (<see cref="ProcessStartInfo.ArgumentList"/>, no shell), the password only in the
/// environment of the child. A failure logs the exit code and the filtered error output (<see cref="PostgresToolOutput.ForLog"/>), never the whole of it.
/// </summary>
public sealed class ProcessPostgresClientTools(IOptions<BackupSettings> settings, ILogger<ProcessPostgresClientTools> logger) : IPostgresClientTools
{
    private readonly BackupSettings _settings = settings.Value;

    public Task DumpAsync(string connectionString, string outputPath, CancellationToken cancellationToken) =>
        RunAsync(PostgresToolCommands.Dump(_settings.PgDumpPath, connectionString, outputPath), cancellationToken);

    public Task RestoreAsync(string connectionString, string dumpPath, CancellationToken cancellationToken) =>
        RunAsync(PostgresToolCommands.Restore(_settings.PgRestorePath, connectionString, dumpPath), cancellationToken);

    public async Task<IReadOnlyList<string>> ListMigrationsAsync(string dumpPath, CancellationToken cancellationToken) =>
        PostgresToolOutput.ParseMigrations(await RunAsync(PostgresToolCommands.ListMigrations(_settings.PgRestorePath, dumpPath), cancellationToken));

    public async Task<string> DumpVersionAsync(CancellationToken cancellationToken) =>
        (await RunAsync(PostgresToolCommands.Version(_settings.PgDumpPath), cancellationToken)).Trim();

    /// <summary>The start of a child for <paramref name="command"/>: its arguments one by one, its environment set on top of the inherited one.</summary>
    internal static ProcessStartInfo StartInfo(PostgresToolCommand command)
    {
        var info = new ProcessStartInfo(command.Tool)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in command.Arguments)
        {
            info.ArgumentList.Add(argument);
        }

        // A password the parent got from its own environment must not reach a tool that was given none.
        info.Environment.Remove("PGPASSWORD");
        // The messages of the tool and the labels of libpq in English whatever the locale of the host (PostgresToolOutput.ForLog keeps a level of the tool only
        // as the C locale prints it; what it drops does not depend on the language).
        info.Environment["LC_ALL"] = "C";
        info.Environment["LC_MESSAGES"] = "C";
        info.Environment["LANG"] = "C";
        foreach (var (name, value) in command.Environment)
        {
            info.Environment[name] = value;
        }

        return info;
    }

    /// <summary>Runs the command to its end and returns its standard output.</summary>
    /// <exception cref="PostgresToolException">The tool did not start or ended with a non-zero exit code.</exception>
    internal async Task<string> RunAsync(PostgresToolCommand command, CancellationToken cancellationToken)
    {
        using var process = new Process { StartInfo = StartInfo(command) };
        try
        {
            process.Start();
        }
        catch (Win32Exception ex)
        {
            var failure = new PostgresToolException(command.Tool, exitCode: null, ex.Message, ex);
            logger.LogError("{Tool} could not start: {Error}", Path.GetFileName(command.Tool), ex.Message);
            throw failure;
        }

        // No input: a tool that waited for one would hang.
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        var errorText = await error;
        if (process.ExitCode != 0)
        {
            logger.LogError(
                "{Tool} ended with exit code {ExitCode}: {Error}", Path.GetFileName(command.Tool), process.ExitCode, PostgresToolOutput.ForLog(errorText, command.Tool));
            throw new PostgresToolException(command.Tool, process.ExitCode, errorText);
        }

        return await output;
    }
}
