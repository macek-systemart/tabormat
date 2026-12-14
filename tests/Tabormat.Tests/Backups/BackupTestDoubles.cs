using System.IO.Compression;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Options;
using Npgsql;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.Backups;

namespace Tabormat.Tests.Backups;

/// <summary>
/// <c>pg_dump</c> and <c>pg_restore</c> without PostgreSQL: a dump is <see cref="DumpContent"/> written to the asked path, a restore records the bytes it
/// was given. <see cref="Failure"/> makes every dump and restore throw; <see cref="DumpGate"/> holds a dump until the test lets it go.
/// </summary>
internal sealed class FakePostgresClientTools : IPostgresClientTools
{
    /// <summary>What a dump writes: the magic of the custom format and zeros, which would compress far below its length.</summary>
    public byte[] DumpContent { get; set; } = [.. "PGDMP"u8.ToArray(), .. new byte[64 * 1024]];

    public string DumpVersion { get; set; } = "pg_dump (PostgreSQL) 17.7 (Debian 17.7-3.pgdg13+1)";

    public IReadOnlyList<string> Migrations { get; set; } = [];

    public Exception? Failure { get; set; }

    public Exception? RestoreFailure { get; set; }

    public TaskCompletionSource? DumpGate { get; set; }

    public TaskCompletionSource DumpStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public List<string> Dumps { get; } = [];

    /// <summary>The bytes of every restored dump, read when the restore ran (the file is temporary).</summary>
    public List<byte[]> Restores { get; } = [];

    public async Task DumpAsync(string connectionString, string outputPath, CancellationToken cancellationToken)
    {
        Dumps.Add(outputPath);
        DumpStarted.TrySetResult();
        if (DumpGate is not null)
        {
            await DumpGate.Task.WaitAsync(cancellationToken);
        }

        if (Failure is not null)
        {
            throw Failure;
        }

        await File.WriteAllBytesAsync(outputPath, DumpContent, cancellationToken);
    }

    public async Task RestoreAsync(string connectionString, string dumpPath, CancellationToken cancellationToken)
    {
        if ((RestoreFailure ?? Failure) is { } failure)
        {
            throw failure;
        }

        Restores.Add(await File.ReadAllBytesAsync(dumpPath, cancellationToken));
    }

    public Task<IReadOnlyList<string>> ListMigrationsAsync(string dumpPath, CancellationToken cancellationToken) => Task.FromResult(Migrations);

    public Task<string> DumpVersionAsync(CancellationToken cancellationToken) =>
        Failure is PostgresToolException { ExitCode: null } missing ? Task.FromException<string>(missing) : Task.FromResult(DumpVersion);
}

/// <summary>The database as the backups see it, set by the test; records whether it was emptied.</summary>
internal sealed class FakeBackupDatabase : IBackupDatabase
{
    public PostgresServerVersion Server { get; set; } = new("17.7 (Debian 17.7-3.pgdg13+1)", 17);

    public string? LastMigration { get; set; } = "20261211180525_Initial";

    public long SizeBytes { get; set; } = 1024 * 1024;

    public RestoreTargetState State { get; set; } = RestoreTargetState.Empty;

    /// <summary>What asking for the state throws (a database that does not exist).</summary>
    public Exception? StateFailure { get; set; }

    public int Clears { get; private set; }

    public Task<PostgresServerVersion> ServerVersionAsync(string connectionString, CancellationToken cancellationToken) => Task.FromResult(Server);

    public Task<string?> LastMigrationAsync(string connectionString, CancellationToken cancellationToken) => Task.FromResult(LastMigration);

    public Task<long> SizeBytesAsync(string connectionString, CancellationToken cancellationToken) => Task.FromResult(SizeBytes);

    public Task<RestoreTargetState> StateAsync(string connectionString, CancellationToken cancellationToken) =>
        StateFailure is null ? Task.FromResult(State) : Task.FromException<RestoreTargetState>(StateFailure);

    public Task ClearAsync(string connectionString, CancellationToken cancellationToken)
    {
        Clears++;
        return Task.CompletedTask;
    }
}

/// <summary>
/// A data folder and a root of the uploads of their own in the temporary directory (the layout of the image: <c>/data</c> and <c>/data/uploads</c>
/// unless the test puts the uploads elsewhere), deleted with the sandbox.
/// </summary>
internal sealed class BackupSandbox : IDisposable
{
    public const string DatabasePassword = "heslo-databaze";

    public static readonly string ConnectionString = new NpgsqlConnectionStringBuilder
    {
        Host = "db.example",
        Port = 5432,
        Database = "tabormat",
        Username = "tabormat",
        Password = DatabasePassword,
    }.ConnectionString;

    public BackupSandbox(bool uploadsInDataPath = false)
    {
        Root = Path.Combine(Path.GetTempPath(), $"tabormat-backups-{Guid.NewGuid():N}");
        DataPath = Path.Combine(Root, "data");
        UploadsPath = uploadsInDataPath ? DataPath : Path.Combine(DataPath, "uploads");
        Directory.CreateDirectory(UploadsPath);
        Paths = new BackupPaths(
            Options.Create(new InstanceSettings { DataPath = DataPath }),
            Options.Create(new FileStorageSettings { BasePath = UploadsPath }),
            new HostingEnvironment { EnvironmentName = "Production", ContentRootPath = Root });
    }

    public string Root { get; }

    public string DataPath { get; }

    public string UploadsPath { get; }

    public BackupPaths Paths { get; }

    public IConfiguration Configuration(string? mailKey = null, string? jwtSecret = null) => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:tabormatdb"] = ConnectionString,
            ["MailSecrets:Key"] = mailKey,
            ["JwtSettings:SecretKey"] = jwtSecret,
        })
        .Build();

    public string Upload(string relativePath, string content)
    {
        var path = Path.Combine(UploadsPath, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    public void Dispose()
    {
        if (Directory.Exists(Root))
        {
            Directory.Delete(Root, recursive: true);
        }
    }
}

/// <summary>A ZIP made entry by entry, for backups the writer would never make (a foreign entry, a path out of the folder, a newer format).</summary>
internal static class TestZip
{
    public static string Manifest(string? lastMigration = "20261211180525_Initial", int formatVersion = 1, string format = "tabormat-backup") =>
        $$"""
          {"format":"{{format}}","formatVersion":{{formatVersion}},"createdAt":"2026-12-12T10:00:00Z","appVersion":"1.2.3","gitSha":"abc",
           "lastMigration":{{(lastMigration is null ? "null" : $"\"{lastMigration}\"")}},"postgresServerVersion":"17.7","pgDumpVersion":"pg_dump (PostgreSQL) 17.7",
           "secretsSource":"file","fileCount":3}
          """;

    public static string Write(string folder, params (string Name, string Content)[] entries)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"backup-{Guid.NewGuid():N}.zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            using var stream = zip.CreateEntry(name).Open();
            stream.Write(Encoding.UTF8.GetBytes(content));
        }

        return path;
    }
}
