using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Tabormat.Application.Security;

namespace Tabormat.Infrastructure.Backups;

/// <summary>
/// A backup ZIP opened for a restore and checked before anything is changed: the manifest (<see cref="BackupManifest"/>), exactly the entries of the format
/// (<c>manifest.json</c>, <c>database.dump</c>, <c>secrets.json</c>, files under <c>uploads/</c>), no name twice, no path that leaves its folder
/// (<c>..</c>, an absolute path, a drive, a backslash) and at most <see cref="MaxEntries"/> entries.
/// </summary>
public sealed class BackupArchiveReader : IAsyncDisposable
{
    public const string DatabaseEntry = "database.dump";
    public const string SecretsEntry = InstanceSecretsFile.FileName;
    public const string UploadsPrefix = "uploads/";

    /// <summary>The most entries a backup may have (a ZIP with millions of empty entries would only cost time and inodes).</summary>
    public const int MaxEntries = 500_000;

    private readonly ZipArchive _archive;

    private BackupArchiveReader(ZipArchive archive, BackupManifest manifest, ZipArchiveEntry database, StoredSecrets? secrets, IReadOnlyList<BackupUpload> uploads)
    {
        _archive = archive;
        Manifest = manifest;
        Database = database;
        Secrets = secrets;
        Uploads = uploads;
    }

    public BackupManifest Manifest { get; }

    /// <summary>The dump of the database (<c>pg_dump -Fc</c>).</summary>
    public ZipArchiveEntry Database { get; }

    /// <summary>The keys of the instance the backup carries; null when it carries none.</summary>
    public StoredSecrets? Secrets { get; }

    /// <summary>The uploaded files, each with its path relative to the root of the uploads (checked, with <c>/</c>).</summary>
    public IReadOnlyList<BackupUpload> Uploads { get; }

    /// <summary>Opens and checks the backup at <paramref name="path"/>.</summary>
    /// <exception cref="BackupFormatException">It is no backup of this format, or an entry is not allowed; nothing was changed.</exception>
    public static async Task<BackupArchiveReader> OpenAsync(string path, CancellationToken cancellationToken)
    {
        ZipArchive archive;
        try
        {
            archive = await ZipFile.OpenReadAsync(path, cancellationToken);
        }
        catch (InvalidDataException)
        {
            throw new BackupFormatException("Soubor není platný ZIP zálohy.");
        }

        try
        {
            return await ReadAsync(archive, cancellationToken);
        }
        catch
        {
            await archive.DisposeAsync();
            throw;
        }
    }

    private static async Task<BackupArchiveReader> ReadAsync(ZipArchive archive, CancellationToken cancellationToken)
    {
        if (archive.Entries.Count > MaxEntries)
        {
            throw new BackupFormatException($"Záloha má {archive.Entries.Count} položek, víc než dovolených {MaxEntries}.");
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        ZipArchiveEntry? manifestEntry = null, database = null, secretsEntry = null;
        var uploads = new List<BackupUpload>();
        foreach (var entry in archive.Entries)
        {
            if (!names.Add(entry.FullName))
            {
                throw new BackupFormatException($"Položka {Shown(entry.FullName)} je v záloze dvakrát.");
            }

            switch (entry.FullName)
            {
                case BackupManifest.EntryName:
                    manifestEntry = entry;
                    continue;
                case DatabaseEntry:
                    database = entry;
                    continue;
                case SecretsEntry:
                    secretsEntry = entry;
                    continue;
            }

            if (!entry.FullName.StartsWith(UploadsPrefix, StringComparison.Ordinal))
            {
                throw new BackupFormatException($"Položka {Shown(entry.FullName)} do zálohy nepatří.");
            }

            var relative = UploadPath(entry.FullName);
            // A folder entry (a name that ends with /) carries nothing; the folders are made for the files.
            if (relative is not null)
            {
                uploads.Add(new BackupUpload(entry, relative));
            }
        }

        if (manifestEntry is null || database is null)
        {
            throw new BackupFormatException("Záloha nemá manifest.json nebo database.dump.");
        }

        var manifest = BackupManifest.Parse(await ReadTextAsync(manifestEntry, cancellationToken));
        StoredSecrets? secrets = null;
        if (secretsEntry is not null)
        {
            try
            {
                secrets = InstanceSecretsFile.Parse(await ReadTextAsync(secretsEntry, cancellationToken));
            }
            catch (JsonException)
            {
                throw new BackupFormatException("Soubor secrets.json v záloze nejde přečíst.");
            }
        }

        return new BackupArchiveReader(archive, manifest, database, secrets, uploads);
    }

    /// <summary>
    /// The path of an entry under <c>uploads/</c> relative to the root of the uploads, or null for a folder entry. Only plain names joined by
    /// <c>/</c>: no empty, <c>.</c> or <c>..</c> segment, no backslash, colon or control character, so no entry can be written outside the root.
    /// </summary>
    /// <exception cref="BackupFormatException">The name could leave the root.</exception>
    public static string? UploadPath(string entryName)
    {
        if (!entryName.StartsWith(UploadsPrefix, StringComparison.Ordinal))
        {
            throw new BackupFormatException($"Položka {Shown(entryName)} do zálohy nepatří.");
        }

        var relative = entryName[UploadsPrefix.Length..];
        var isFolder = relative.EndsWith('/');
        relative = relative.TrimEnd('/');
        if (relative.Length == 0)
        {
            return null;
        }

        CheckSegments(entryName, relative);
        return isFolder ? null : relative;
    }

    private static void CheckSegments(string entryName, string relative)
    {
        foreach (var segment in relative.Split('/'))
        {
            if (segment.Length == 0 || segment is "." or ".." || segment.Any(c => c is '\\' or ':' || char.IsControl(c)))
            {
                throw new BackupFormatException($"Položka {Shown(entryName)} míří mimo složku souborů, obnova ji odmítá.");
            }
        }
    }

    /// <summary>A name from the ZIP for a message: quoted and at most 120 characters (it comes from the file).</summary>
    private static string Shown(string name) => $"„{(name.Length <= 120 ? name : name[..120] + "…")}“";

    private static async Task<string> ReadTextAsync(ZipArchiveEntry entry, CancellationToken cancellationToken)
    {
        // A manifest or keys of more than 1 MB are no backup of this format.
        if (entry.Length > 1024 * 1024)
        {
            throw new BackupFormatException($"Položka {entry.FullName} je příliš velká.");
        }

        await using var stream = await entry.OpenAsync(cancellationToken);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return await reader.ReadToEndAsync(cancellationToken);
    }

    public ValueTask DisposeAsync() => _archive.DisposeAsync();
}

/// <summary>An uploaded file in a backup: its entry and its checked path relative to the root of the uploads.</summary>
public sealed record BackupUpload(ZipArchiveEntry Entry, string RelativePath);
