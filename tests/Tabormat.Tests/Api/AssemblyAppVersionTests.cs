using System.Reflection;
using Tabormat.Api.Startup;

namespace Tabormat.Tests.Api;

// The version of the build (IAppVersion): Directory.Build.props writes `{Version}+{GIT_SHA}` into the informational version, or only the version without a SHA.
// GET api/system/version, the footer and the manifest of a backup read it apart; the deployment scripts compare `gitSha` with the commit they deployed.
[TestFixture]
public class AssemblyAppVersionTests
{
    [TestCase("1.2.3+0123456789abcdef0123456789abcdef01234567", "1.2.3", "0123456789abcdef0123456789abcdef01234567")]
    [TestCase("1.3.0-rc.1+abc1234", "1.3.0-rc.1", "abc1234")]
    [TestCase("0.0.0-dev+e2e", "0.0.0-dev", "e2e")]
    [TestCase(" 2.0.0 + abc ", "2.0.0", "abc")]
    public void AVersionWithACommit_IsSplitAtThePlus(string informational, string version, string gitSha) =>
        Assert.That(AssemblyAppVersion.Parse(informational), Is.EqualTo((version, gitSha)));

    // A build without GIT_SHA (dotnet run, the tests) carries only the version.
    [TestCase("0.0.0-dev", "0.0.0-dev")]
    [TestCase("1.2.3", "1.2.3")]
    public void AVersionWithoutACommit_HasAnUnknownCommit(string informational, string version) =>
        Assert.That(AssemblyAppVersion.Parse(informational), Is.EqualTo((version, AssemblyAppVersion.UnknownGitSha)));

    // SemVer allows a plus only once; whatever follows the first one is the build metadata, here the commit.
    [Test]
    public void OnlyTheFirstPlus_Splits() =>
        Assert.That(AssemblyAppVersion.Parse("1.2.3+abc+def"), Is.EqualTo(("1.2.3", "abc+def")));

    [TestCase(null)]
    [TestCase("")]
    [TestCase("  ")]
    [TestCase("+")]
    public void ANoValue_GivesTheDefaults(string? informational) =>
        Assert.That(AssemblyAppVersion.Parse(informational), Is.EqualTo((AssemblyAppVersion.UnknownVersion, AssemblyAppVersion.UnknownGitSha)));

    [Test]
    public void ACommitWithoutAVersion_KeepsTheCommit() =>
        Assert.That(AssemblyAppVersion.Parse("+abc1234"), Is.EqualTo((AssemblyAppVersion.UnknownVersion, "abc1234")));

    // The parameterless constructor (the one the API registers) reads the attribute of the API assembly the SDK writes.
    [Test]
    public void TheRegisteredVersion_IsTheInformationalVersionOfTheApi()
    {
        var informational = typeof(AssemblyAppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

        var version = new AssemblyAppVersion();

        Assert.That((version.Version, version.GitSha), Is.EqualTo(AssemblyAppVersion.Parse(informational)));
        Assert.That(version.Version, Does.Match(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$"), "a SemVer without the build metadata");
    }
}
