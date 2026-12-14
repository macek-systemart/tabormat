using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;

namespace Tabormat.Infrastructure.Backups;

/// <summary>
/// Where the backups read and write: the data folder of the instance (<c>Instance:DataPath</c>) with <c>secrets.json</c>, <c>setup-token</c> and <c>keys/</c>, its
/// folder <c>backups/</c> (the dumps before migrations and the temporary files <c>.tmp-*</c> of a backup or a restore in progress) and the root of the
/// uploaded files (<c>FileStorage:BasePath</c>, resolved the way <c>LocalFileStorageService</c> resolves it).
/// </summary>
public sealed class BackupPaths(IOptions<InstanceSettings> instance, IOptions<FileStorageSettings> fileStorage, IHostEnvironment environment)
{
    public const string FolderName = "backups";
    private const string TemporaryPrefix = ".tmp-";

    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    // Resolved when a file is touched, like the rest of the data folder: a host that never backs up needs no path.
    private readonly Lazy<string> _dataPath = new(() => InstanceSettings.ResolveDataPath(instance.Value.DataPath, environment.ContentRootPath));
    private readonly Lazy<string> _uploadsRoot = new(() => Path.GetFullPath(fileStorage.Value.BasePath));

    public string DataPath => _dataPath.Value;

    public string Folder => Path.Combine(DataPath, FolderName);

    public string UploadsRoot => _uploadsRoot.Value;

    public string SecretsFile => Path.Combine(DataPath, InstanceSecretsFile.FileName);

    public string SetupTokenFile => Path.Combine(DataPath, SetupTokenStore.FileName);

    /// <summary>The keys of DataProtection (<c>keys/dataprotection</c>): they belong to the instance, a backup leaves them out and a restore keeps them.</summary>
    public string KeysFolder => Path.Combine(DataPath, InstanceSettings.KeysFolderName);

    /// <summary>
    /// Whether <paramref name="path"/> is one of the data folder's own files (the keys, the token of the setup, the folder of the backups), which are never
    /// uploads where the root of the uploads holds them.
    /// </summary>
    public bool IsOwnFile(string path) =>
        IsInside(path, Folder) || IsInside(path, SecretsFile) || IsInside(path, SetupTokenFile) || IsInside(path, KeysFolder);

    /// <summary>A new temporary file in <see cref="Folder"/> (created readable by the owner only, empty); the caller deletes it.</summary>
    public string NewTemporaryFile(string extension)
    {
        EnsureFolder();
        var path = Path.Combine(Folder, $"{TemporaryPrefix}{Guid.NewGuid():N}{extension}");
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using (new FileStream(path, options))
        {
        }

        return path;
    }

    /// <summary>Creates <see cref="Folder"/> (0700 where it is made here).</summary>
    public void EnsureFolder()
    {
        if (Directory.Exists(Folder))
        {
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(Folder);
        }
        else
        {
            Directory.CreateDirectory(Folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>Deletes the temporary files a backup or a restore left behind when the process ended in the middle (the start calls it).</summary>
    public void CleanTemporaryFiles()
    {
        if (!Directory.Exists(Folder))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(Folder, TemporaryPrefix + "*"))
        {
            TryDelete(file);
        }
    }

    /// <summary>Whether <paramref name="path"/> is <paramref name="folder"/> or lies inside it (full paths).</summary>
    public static bool IsInside(string path, string folder)
    {
        var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
        var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar);
        return full.Equals(root, PathComparison) || full.StartsWith(root + Path.DirectorySeparatorChar, PathComparison);
    }

    /// <summary>
    /// The free space of the file system that holds <paramref name="folder"/>: the deepest mount point above it (a volume on <c>/data</c>, not the root
    /// of the container); null when none is known, then nothing is checked.
    /// </summary>
    public static long? FreeSpace(string folder)
    {
        var full = Path.GetFullPath(folder);
        var drive = DriveInfo.GetDrives()
            .Where(d => d.IsReady && IsInside(full, d.RootDirectory.FullName))
            .MaxBy(d => d.RootDirectory.FullName.Length);
        return drive?.AvailableFreeSpace;
    }

    public static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A temporary file that cannot go now goes at the next start.
        }
    }
}
