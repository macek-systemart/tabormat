namespace Tabormat.Tests.TestDoubles;

/// <summary>
/// Soubory repozitáře (konfigurace, compose) čtené ze zdrojové cesty, ne z výstupní složky testů: do ní kopírují
/// <c>appsettings.json</c> referencované webové projekty a vyhraje ten, který se kopíroval
/// poslední. Kořen repozitáře je nejbližší nadřazená složka se <c>Tabormat.slnx</c> (worktree tak nesáhne na soubory
/// hlavního checkoutu).
/// </summary>
public static class RepositoryFiles
{
    private const string SolutionFile = "Tabormat.slnx";

    public static string Find(string relativePath)
    {
        var path = Path.Combine(Root, relativePath);
        return File.Exists(path) ? path : throw new FileNotFoundException($"{relativePath} v repozitáři {Root}", path);
    }

    public static string Root
    {
        get
        {
            for (var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, SolutionFile)))
                {
                    return directory.FullName;
                }
            }
            throw new DirectoryNotFoundException($"{SolutionFile} nad {TestContext.CurrentContext.TestDirectory}");
        }
    }
}
