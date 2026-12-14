using Tabormat.Shared;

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
}
