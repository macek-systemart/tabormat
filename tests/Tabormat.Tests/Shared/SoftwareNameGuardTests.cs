using System.Text.RegularExpressions;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Shared;

/// <summary>
/// The words of the box, in every source of the application (texts and comments, the migrations, the generated client and the contract aside): the software is
/// written "Tabormat", without the accent, and an instance belongs to its own organization, so no text sends its reader to the operator of a platform
/// ("napište nám", "provozovatel platformy"); what to do is said of the administrator of the installation.
/// </summary>
[TestFixture]
public class SoftwareNameGuardTests
{
    private static readonly (Regex Pattern, string Use)[] Rules =
    [
        (new Regex("T[áÁ]bormat", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), "Tabormat (the name of the software has no accent)"),
        (new Regex("napište nám", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), "what the administrator of the installation does"),
        (new Regex(@"(?<!\p{L})platform(a|y|ě|u|ou|ami|ách)(?!\p{L})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
            "the application or the installation (an instance is no platform)"),
    ];

    private static readonly string[] Extensions = [".cs", ".razor", ".js", ".html", ".css", ".json"];

    private static readonly string[] SkippedDirectories = ["bin", "obj", "node_modules", "Migrations", "contract"];

    [Test]
    public void Sources_NameTheSoftwareTabormat_AndNoOperatorOfAPlatform()
    {
        var src = Path.Combine(RepositoryFiles.Root, "src");
        var offenders = Sources(src)
            .SelectMany(file => File.ReadLines(file).Select((text, index) => (File: file, Line: index + 1, Text: text)))
            .SelectMany(line => Rules.Where(rule => rule.Pattern.IsMatch(line.Text))
                .Select(rule => $"{Path.GetRelativePath(RepositoryFiles.Root, line.File)}:{line.Line}: use {rule.Use} – {line.Text.Trim()}"))
            .ToList();

        Assert.That(offenders, Is.Empty, string.Join(Environment.NewLine, offenders));
    }

    [Test]
    public void TheRules_FindWhatTheyAreFor()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Rules[0].Pattern.IsMatch("Vítejte zpět v Tábormatu"), Is.True);
            Assert.That(Rules[0].Pattern.IsMatch("Tabormat"), Is.False);
            Assert.That(Rules[1].Pattern.IsMatch("Pokud potíže přetrvají, napište nám."), Is.True);
            Assert.That(Rules[2].Pattern.IsMatch("Kontaktujte provozovatele platformy."), Is.True);
            Assert.That(Rules[2].Pattern.IsMatch("Platforma teď nemůže"), Is.True);
            Assert.That(Rules[2].Pattern.IsMatch("a multi-platform image for every platform"), Is.False, "English words are not Czech ones");
        });
    }

    private static IEnumerable<string> Sources(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory))
        {
            if (Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase) && !file.EndsWith(".Generated.cs", StringComparison.Ordinal))
            {
                yield return file;
            }
        }

        foreach (var child in Directory.EnumerateDirectories(directory))
        {
            if (SkippedDirectories.Contains(Path.GetFileName(child), StringComparer.Ordinal))
            {
                continue;
            }

            foreach (var file in Sources(child))
            {
                yield return file;
            }
        }
    }
}
