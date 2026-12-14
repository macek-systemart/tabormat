namespace Tabormat.Application.Security;

/// <summary>
/// A file only its owner can read (mode 0600 in a folder of 0700 where the folder is made here): the instance's own secrets in its data folder
/// (<c>secrets.json</c>, <c>setup-token</c>). The file is written to a temporary one first and moved over the old one, so a start that is
/// interrupted never leaves half a file. Windows has no Unix modes; the folder's access rights are all there is.
/// </summary>
public static class PrivateFile
{
    /// <exception cref="IOException">The folder or the file cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder or the file is not writable by this user.</exception>
    public static void WriteAllText(string path, string content)
    {
        var folder = Path.GetDirectoryName(path)!;
        if (!Directory.Exists(folder))
        {
            if (OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(folder);
            }
            else
            {
                Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        var temporary = path + ".tmp";
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            // Created readable by the owner only, never wider for a moment (a chmod after the write would leave a window).
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using (var stream = new FileStream(temporary, options))
        using (var writer = new StreamWriter(stream))
        {
            writer.Write(content);
        }

        File.Move(temporary, path, overwrite: true);
    }
}
