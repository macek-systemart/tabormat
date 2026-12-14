using Microsoft.EntityFrameworkCore;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.Backups;
using Tabormat.Infrastructure.Data;

namespace Tabormat.Api.Startup;

/// <summary>
/// <c>dotnet Tabormat.Api.dll restore &lt;zip|dump|-&gt; [--force]</c>: restores a backup into the database and the data folder of this instance
/// (<see cref="BackupRestorer"/>) with the same configuration the application reads (appsettings, <c>ASPNETCORE_ENVIRONMENT</c>, variables of the
/// environment), without a web host and without the start making keys (the backup brings its own). <c>-</c> reads the file from the standard input
/// (<c>docker compose run -T … restore - &lt; zaloha.zip</c>). One implementation for Docker Compose (<c>deploy/compose/restore.sh</c>) and the hostings
/// with a shell. Exit 0 restored, 1 failed, 2 refused (nothing changed). The application is restarted afterwards.
/// </summary>
public static class RestoreCommand
{
    public const string Name = "restore";

    private const string Usage =
        """
        Použití: dotnet Tabormat.Api.dll restore <soubor|-> [--force]
          <soubor>  záloha ZIP stažená v aplikaci, nebo dump databáze (pg_dump -Fc); - = ze standardního vstupu
          --force   nahradit databázi s účty a existující soubory (databáze se předtím uloží do backups/pre-restore-*.dump)
        Kódy: 0 obnoveno, 1 chyba, 2 odmítnuto (nic se nezměnilo). Po obnově restartujte aplikaci.
        """;

    /// <summary>The command of the image: the console, the standard input and the configuration of the process.</summary>
    public static Task<int> RunAsync(string[] args) =>
        RunAsync(args, new RestoreCommandHost(Console.OpenStandardInput(), Console.Out, Console.Error), CancellationToken.None);

    internal static async Task<int> RunAsync(string[] args, RestoreCommandHost host, CancellationToken cancellationToken)
    {
        string? input = null;
        var force = false;
        foreach (var argument in args)
        {
            switch (argument)
            {
                case "--force":
                    force = true;
                    break;
                case "-h" or "--help":
                    await host.Output.WriteLineAsync(Usage);
                    return RestoreExitCodes.Restored;
                case "-" when input is null:
                case not null when !argument.StartsWith('-') && input is null:
                    input = argument;
                    break;
                default:
                    await host.Error.WriteLineAsync($"Neznámý argument „{argument}“.");
                    await host.Error.WriteLineAsync(Usage);
                    return RestoreExitCodes.Refused;
            }
        }

        if (input is null)
        {
            await host.Error.WriteLineAsync(Usage);
            return RestoreExitCodes.Refused;
        }

        // No arguments for the builder: the command line would become configuration.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [], EnvironmentName = host.EnvironmentName });
        builder.Logging.ClearProviders();
        host.Configure?.Invoke(builder.Configuration);
        // DATABASE_URL of Railway and Render, as the application reads it (their shell is where the command runs).
        HostingDefaults.Apply(builder.Configuration);
        builder.Services.Configure<BackupSettings>(builder.Configuration.GetSection(BackupSettings.SectionName));
        builder.Services.Configure<InstanceSettings>(builder.Configuration.GetSection(InstanceSettings.SectionName));
        builder.Services.Configure<FileStorageSettings>(builder.Configuration.GetSection(FileStorageSettings.SectionName));
        builder.Services.AddDbContext<TabormatDbContext>(options => options.UseNpgsql(builder.Configuration.GetConnectionString("tabormatdb")));
        builder.Services.AddBackupRestore();
        host.ConfigureServices?.Invoke(builder.Services);

        await using var app = builder.Build();
        var paths = app.Services.GetRequiredService<BackupPaths>();
        IReadOnlyCollection<string> known;
        using (var scope = app.Services.CreateScope())
        {
            known = scope.ServiceProvider.GetRequiredService<TabormatDbContext>().Database.GetMigrations().ToHashSet(StringComparer.Ordinal);
        }

        string? spooled = null;
        try
        {
            if (input == "-")
            {
                // The ZIP needs to seek and a pipe cannot: the input goes to a temporary file in the data folder first.
                spooled = paths.NewTemporaryFile(".restore");
                await using (var file = new FileStream(spooled, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                {
                    await host.Input.CopyToAsync(file, cancellationToken);
                }

                input = spooled;
            }

            return await app.Services.GetRequiredService<BackupRestorer>().RestoreAsync(
                input, new RestoreOptions(force, known), host.Output, host.Error, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await host.Error.WriteLineAsync($"Obnova selhala: vstup nejde uložit do {paths.Folder} ({ex.GetType().Name}). Nic se nezměnilo.");
            return RestoreExitCodes.Failed;
        }
        finally
        {
            if (spooled is not null)
            {
                BackupPaths.TryDelete(spooled);
            }
        }
    }
}

/// <summary>
/// Where the command reads and writes: the standard input, the output for the administrator, the errors; in the tests also the environment and extra
/// configuration and services, because tests that run side by side cannot set the variables of the process.
/// </summary>
internal sealed record RestoreCommandHost(Stream Input, TextWriter Output, TextWriter Error)
{
    /// <summary>The environment of the host; null = the one of the process (<c>ASPNETCORE_ENVIRONMENT</c>).</summary>
    public string? EnvironmentName { get; init; }

    /// <summary>Configuration added after the defaults (wins over appsettings and the environment).</summary>
    public Action<IConfigurationBuilder>? Configure { get; init; }

    public Action<IServiceCollection>? ConfigureServices { get; init; }
}
