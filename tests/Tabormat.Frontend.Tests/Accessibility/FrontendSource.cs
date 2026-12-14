namespace Tabormat.Frontend.Tests.Accessibility;

/// <summary>
/// Locates the Tabormat.Frontend sources (Tailwind design tokens, .razor/.cs markup) from the test output directory,
/// so design-system guards run against the files that are actually built.
/// </summary>
internal static class FrontendSource
{
    private static readonly Lazy<string> ProjectDirectory = new(FindProjectDirectory);

    public static string Directory => ProjectDirectory.Value;

    public static string ReadStyles() => File.ReadAllText(Path.Combine(Directory, "Styles", "app.css"));

    /// <summary>All hand-written .razor and .cs files of the frontend (no build output, no generated API client).</summary>
    public static IEnumerable<string> MarkupFiles()
    {
        return System.IO.Directory.EnumerateFiles(Directory, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".razor", StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal))
            .Where(f => !IsExcluded(Path.GetRelativePath(Directory, f)))
            .OrderBy(f => f, StringComparer.Ordinal);
    }

    public static string Relative(string path) => Path.GetRelativePath(Directory, path).Replace('\\', '/');

    private static bool IsExcluded(string relativePath)
    {
        var first = relativePath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
        return first is "bin" or "obj" or "node_modules" or "ApiClient";
    }

    private static string FindProjectDirectory()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Tabormat.slnx")))
            {
                return Path.Combine(dir.FullName, "src", "Tabormat.Frontend");
            }
        }

        throw new InvalidOperationException($"Tabormat.slnx not found above {AppContext.BaseDirectory}.");
    }
}
