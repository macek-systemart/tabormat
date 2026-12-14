using System.Reflection;
using Tabormat.Shared;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Shared;

// The link to the notes of a release is built from a version read from a downloaded file (latest.json).
[TestFixture]
public class ProjectLinksTests
{
    [Test]
    public void TheNotesOfARelease_AreTheTagOfItsVersion() =>
        Assert.That(ProjectLinks.ReleaseNotes("1.2.3"), Is.EqualTo("https://github.com/macek-systemart/tabormat/releases/tag/v1.2.3"));

    // The version comes from a downloaded file; whatever it carries stays one segment of the path.
    [Test]
    public void TheVersionInTheNotes_IsEscaped() =>
        Assert.That(ProjectLinks.ReleaseNotes("1.0.0/../x?y"), Is.EqualTo("https://github.com/macek-systemart/tabormat/releases/tag/v1.0.0%2F..%2Fx%3Fy"));

    // Every address of the project's web, read from the class so a new one is checked too.
    private static IEnumerable<TestCaseData> WebsiteLinks() =>
        typeof(ProjectLinks).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (f.Name, Value: (string)f.GetRawConstantValue()!))
            .Where(link => link.Value.StartsWith(ProjectLinks.Website + "/", StringComparison.Ordinal))
            .Select(link => new TestCaseData(link.Value).SetArgDisplayNames(link.Name));

    // Regression: the backups page and the About page linked /docs/zalohy and /docs/aktualizace, pages the web does not have
    // (its documentation is under /dokumentace/). A page of the web is a file of web/src/content/docs (Starlight), a static
    // file is in web/public.
    [TestCaseSource(nameof(WebsiteLinks))]
    public void AnAddressOfTheWeb_IsAPageOrAFileOfTheWeb(string link)
    {
        var path = link[(ProjectLinks.Website.Length + 1)..].Trim('/');
        var docs = Path.Combine(RepositoryFiles.Root, "web", "src", "content", "docs");
        var candidates = new[]
        {
            Path.Combine(RepositoryFiles.Root, "web", "public", path),
            Path.Combine(docs, path + ".md"),
            Path.Combine(docs, path + ".mdx"),
            Path.Combine(docs, path, "index.md"),
            Path.Combine(docs, path, "index.mdx"),
        };

        Assert.That(candidates.Any(File.Exists), Is.True, $"{link}: none of {string.Join(", ", candidates)}");
    }

    [Test]
    public void TheLicence_IsTheLicenceFileOfTheRepository()
    {
        Assert.That(ProjectLinks.License, Is.EqualTo(ProjectLinks.Source + "/blob/main/LICENSE"));
        Assert.That(File.Exists(Path.Combine(RepositoryFiles.Root, "LICENSE")), Is.True);
    }
}
