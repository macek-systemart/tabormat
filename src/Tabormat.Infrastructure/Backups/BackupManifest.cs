using System.Text.Json;
using System.Text.Json.Serialization;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.Backups;

/// <summary>
/// <c>manifest.json</c> of a backup ZIP (format <c>tabormat-backup</c>, version 1; a contract for the distribution and the web too): when and from which
/// build it was made, the newest migration of the database it holds, the versions of the server and of <c>pg_dump</c>, where the keys in it came from and
/// how many entries the ZIP has (the manifest included). A restore refuses a format it does not know and a migration newer than its build.
/// </summary>
public sealed record BackupManifest
{
    public const string EntryName = "manifest.json";
    public const string FormatName = "tabormat-backup";
    public const int CurrentFormatVersion = 1;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        // Before the attribute of the enum: the manifest writes file|environment.
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public string Format { get; init; } = FormatName;

    public int FormatVersion { get; init; } = CurrentFormatVersion;

    /// <summary>When the backup started (UTC).</summary>
    public DateTime CreatedAt { get; init; }

    public string AppVersion { get; init; } = string.Empty;

    public string GitSha { get; init; } = string.Empty;

    /// <summary>The newest migration of the dumped database; null for a database without migrations.</summary>
    public string? LastMigration { get; init; }

    public string PostgresServerVersion { get; init; } = string.Empty;

    public string PgDumpVersion { get; init; } = string.Empty;

    public InstanceSecretsSource SecretsSource { get; init; }

    /// <summary>The entries of the ZIP, this manifest included.</summary>
    public int FileCount { get; init; }

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    /// <summary>The manifest of <paramref name="json"/>.</summary>
    /// <exception cref="BackupFormatException">It is no manifest of a backup of Tabormat, or one of a newer format.</exception>
    public static BackupManifest Parse(string json)
    {
        BackupManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<BackupManifest>(json, Options);
        }
        catch (JsonException)
        {
            manifest = null;
        }

        if (manifest is null || manifest.Format != FormatName)
        {
            throw new BackupFormatException("Soubor není záloha Tabormatu (manifest.json nemá formát tabormat-backup).");
        }

        if (manifest.FormatVersion != CurrentFormatVersion)
        {
            throw new BackupFormatException(
                $"Záloha má formát verze {manifest.FormatVersion}, tato verze Tabormatu zná jen verzi {CurrentFormatVersion}. " +
                $"Obnovte ji verzí aplikace, ze které je ({manifest.AppVersion}), nebo novější.");
        }

        return manifest;
    }
}

/// <summary>The file is no backup this build restores; nothing was changed.</summary>
public sealed class BackupFormatException(string message) : Exception(message);
