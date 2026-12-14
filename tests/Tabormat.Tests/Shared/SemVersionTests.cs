using Tabormat.Shared;

namespace Tabormat.Tests.Shared;

/// <summary>
/// The versions of the builds and of <c>latest.json</c> (Semantic Versioning 2.0.0): a strict parse, and the precedence of the specification by which
/// the banner of a new version decides whether the newest release is newer than the running build.
/// </summary>
[TestFixture]
public class SemVersionTests
{
    [TestCase("0.0.0", 0, 0, 0, "", "")]
    [TestCase("1.2.3", 1, 2, 3, "", "")]
    [TestCase("10.20.30", 10, 20, 30, "", "")]
    [TestCase("0.0.0-dev", 0, 0, 0, "dev", "")]
    [TestCase("1.3.0-rc.1", 1, 3, 0, "rc.1", "")]
    [TestCase("1.0.0-alpha-a.b-c-somethinglong+build.1-aef.1-its-okay", 1, 0, 0, "alpha-a.b-c-somethinglong", "build.1-aef.1-its-okay")]
    [TestCase("0.0.0-dev+0123abc", 0, 0, 0, "dev", "0123abc")]
    [TestCase("2147483647.0.0", int.MaxValue, 0, 0, "", "")]
    public void AVersionOfTheSpecification_Parses(string text, int major, int minor, int patch, string prerelease, string build)
    {
        Assert.That(SemVersion.TryParse(text, out var version), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(version.Major, Is.EqualTo(major));
            Assert.That(version.Minor, Is.EqualTo(minor));
            Assert.That(version.Patch, Is.EqualTo(patch));
            Assert.That(version.Prerelease, Is.EqualTo(prerelease));
            Assert.That(version.Build, Is.EqualTo(build));
            Assert.That(version.IsPrerelease, Is.EqualTo(prerelease.Length > 0));
            Assert.That(version.ToString(), Is.EqualTo(text), "the text of a version is the version");
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase(" 1.2.3")]
    [TestCase("1.2.3 ")]
    [TestCase("1.2.3\n", TestName = "AClosingLineBreak")]
    [TestCase("v1.2.3", TestName = "APrefixV")]
    [TestCase("1.2")]
    [TestCase("1.2.3.4")]
    [TestCase("01.2.3", TestName = "ALeadingZero")]
    [TestCase("1.02.3")]
    [TestCase("1.2.03")]
    [TestCase("1.2.3-01", TestName = "ALeadingZeroInANumericPrerelease")]
    [TestCase("1.2.3-", TestName = "AnEmptyPrerelease")]
    [TestCase("1.2.3-rc..1", TestName = "AnEmptyIdentifier")]
    [TestCase("1.2.3+", TestName = "EmptyBuildMetadata")]
    [TestCase("1.2.3-rc_1", TestName = "AnUnderscore")]
    [TestCase("1.2.3-rс", TestName = "ANonAsciiLetter")]
    [TestCase("١.2.3", TestName = "ANonAsciiDigit")]
    [TestCase("1.2.3-١", TestName = "ANonAsciiDigitInThePrerelease")]
    [TestCase("2147483648.0.0", TestName = "ANumberTooBig")]
    [TestCase("<script>alert(1)</script>")]
    public void AnythingElse_DoesNotParse(string? text) =>
        Assert.That(SemVersion.TryParse(text, out _), Is.False);

    [Test]
    public void AVeryLongText_DoesNotParse() =>
        Assert.That(SemVersion.TryParse("1.2.3-" + new string('a', SemVersion.MaxLength), out _), Is.False);

    // The example of precedence of the specification (§11), each lower than the next one.
    private static readonly string[] Ascending =
    [
        "0.0.0-dev", "0.9.9", "1.0.0-alpha", "1.0.0-alpha.1", "1.0.0-alpha.beta", "1.0.0-beta", "1.0.0-beta.2", "1.0.0-beta.11", "1.0.0-rc.1", "1.0.0",
        "1.0.1", "1.1.0", "1.10.0", "2.0.0",
    ];

    [Test]
    public void ThePrecedence_IsThatOfTheSpecification()
    {
        var parsed = Ascending.Select(Parse).ToList();
        for (var i = 0; i < parsed.Count - 1; i++)
        {
            Assert.That(parsed[i] < parsed[i + 1], Is.True, $"{parsed[i]} < {parsed[i + 1]}");
            Assert.That(parsed[i + 1] > parsed[i], Is.True, $"{parsed[i + 1]} > {parsed[i]}");
            Assert.That(parsed[i].CompareTo(parsed[i + 1]), Is.Negative);
        }

        var sorted = Enumerable.Reverse(parsed).ToList();
        sorted.Sort();
        Assert.That(sorted.Select(v => v.ToString()), Is.EqualTo(Ascending));
    }

    [Test]
    public void TheBuildMetadata_TakesNoPartInTheOrder()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Parse("1.2.3+abc").CompareTo(Parse("1.2.3+def")), Is.Zero);
            Assert.That(Parse("1.2.3+abc").CompareTo(Parse("1.2.3")), Is.Zero);
            Assert.That(Parse("1.2.3+abc") >= Parse("1.2.3"), Is.True);
            Assert.That(Parse("1.2.3+abc") <= Parse("1.2.3"), Is.True);
        });
    }

    [Test]
    public void ANumericPrereleaseIdentifierOfAnyLength_IsComparedAsANumber()
    {
        // Bigger than any integer type: the longer number is the bigger one.
        Assert.That(Parse("1.0.0-rc.99999999999999999999") > Parse("1.0.0-rc.100"), Is.True);
        Assert.That(Parse("1.0.0-rc.10") > Parse("1.0.0-rc.9"), Is.True);
    }

    [Test]
    public void ARelease_IsNewerThanItsPrerelease_AndOlderThanTheNextPrerelease()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Parse("1.3.0") > Parse("1.3.0-rc.1"), Is.True);
            Assert.That(Parse("1.3.0-rc.1") > Parse("1.2.9"), Is.True);
            Assert.That(Parse("1.3.0").CompareTo(null), Is.Positive);
        });
    }

    private static SemVersion Parse(string text)
    {
        Assert.That(SemVersion.TryParse(text, out var version), Is.True, text);
        return version;
    }
}
