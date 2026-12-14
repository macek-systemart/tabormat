using System.Runtime.Versioning;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

/// <summary>
/// The token of the first-run setup: the environment's wins, otherwise a start of an instance whose setup is open makes one, logs it and keeps it in
/// the data folder (0600); it is compared in constant time and goes with the setup.
/// </summary>
[TestFixture]
public class SetupTokenStoreTests
{
    private const string Configured = "token-z-prostredi-0123456789";

    private string _folder = null!;
    private RecordingLogger<SetupTokenStore> _logger = null!;

    [SetUp]
    public void SetUp()
    {
        _folder = Path.Combine(Path.GetTempPath(), $"tabormat-setup-token-{Guid.NewGuid():N}");
        _logger = new RecordingLogger<SetupTokenStore>();
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private string TokenFile => Path.Combine(_folder, SetupTokenStore.FileName);

    private SetupTokenStore Store(string? token = null, string? dataPath = null) => new(
        Options.Create(new SetupSettings { Token = token ?? string.Empty }),
        Options.Create(new InstanceSettings { DataPath = dataPath ?? _folder }),
        new HostingEnvironment { EnvironmentName = "Production", ContentRootPath = Path.GetTempPath() },
        _logger);

    [Test]
    public void ConfiguredToken_Matches_AndNothingIsWritten()
    {
        var store = Store(Configured);
        store.Initialize(setupOpen: true);

        Assert.Multiple(() =>
        {
            Assert.That(store.Matches(Configured), Is.True);
            Assert.That(store.Matches("  " + Configured + "\n"), Is.True, "pasted with its line break");
            Assert.That(Directory.Exists(_folder), Is.False, "the folder is not touched");
            Assert.That(_logger.Entries.Any(e => e.Message.Contains(Configured)), Is.False, "the token of the environment is never logged");
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("jiny-token-0123456789")]
    [TestCase("token-z-prostredi-012345678")]
    [TestCase("token-z-prostredi-01234567890")]
    public void WrongOrMissingToken_DoesNotMatch(string? candidate)
    {
        var store = Store(Configured);
        store.Initialize(setupOpen: true);

        Assert.That(store.Matches(candidate), Is.False);
    }

    [Test]
    public void BeforeItIsInitialized_NothingMatches()
    {
        Assert.That(Store(Configured).Matches(Configured), Is.False);
    }

    [Test]
    public void OpenSetupWithoutConfiguredToken_MakesOneKeepsItAndLogsIt()
    {
        var store = Store();
        store.Initialize(setupOpen: true);

        var written = File.ReadAllText(TokenFile).Trim();
        Assert.Multiple(() =>
        {
            Assert.That(written.Length, Is.GreaterThanOrEqualTo(32), "at least 128 bits as text");
            Assert.That(store.Matches(written), Is.True);
            Assert.That(_logger.Entries.Any(e => e.Level == LogLevel.Warning && e.Message.Contains(written) && e.Message.Contains(TokenFile)), Is.True,
                "the operator finds the token and where it is kept in the log");
        });
    }

    [Test]
    [UnsupportedOSPlatform("windows")]
    public void MadeToken_IsReadableByItsOwnerOnly()
    {
        Assume.That(OperatingSystem.IsWindows(), Is.False);
        Store().Initialize(setupOpen: true);

        Assert.That(File.GetUnixFileMode(TokenFile), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
    }

    [Test]
    public void MadeTokens_DifferEveryTime()
    {
        Store().Initialize(setupOpen: true);
        var first = File.ReadAllText(TokenFile).Trim();
        File.Delete(TokenFile);
        Store().Initialize(setupOpen: true);

        Assert.That(File.ReadAllText(TokenFile).Trim(), Is.Not.EqualTo(first));
    }

    [Test]
    public void NextStart_ReadsTheSameTokenFromTheFile_AndLogsItAgain()
    {
        Store().Initialize(setupOpen: true);
        var written = File.ReadAllText(TokenFile);

        var next = Store();
        next.Initialize(setupOpen: true);

        Assert.Multiple(() =>
        {
            Assert.That(next.Matches(written.Trim()), Is.True);
            Assert.That(File.ReadAllText(TokenFile), Is.EqualTo(written));
            Assert.That(_logger.Entries.Count(e => e.Message.Contains(written.Trim())), Is.EqualTo(2), "the operator who missed it finds it after any restart");
        });
    }

    [Test]
    public void TheTokenOfTheEnvironment_WinsOverTheFile()
    {
        Store().Initialize(setupOpen: true);
        var fromFile = File.ReadAllText(TokenFile).Trim();

        var store = Store(Configured);
        store.Initialize(setupOpen: true);

        Assert.Multiple(() =>
        {
            Assert.That(store.Matches(Configured), Is.True);
            Assert.That(store.Matches(fromFile), Is.False);
        });
    }

    [Test]
    public void AFileThatIsTooShort_IsReplaced()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(TokenFile, "kratky");

        var store = Store();
        store.Initialize(setupOpen: true);

        var written = File.ReadAllText(TokenFile).Trim();
        Assert.Multiple(() =>
        {
            Assert.That(written, Is.Not.EqualTo("kratky"));
            Assert.That(store.Matches(written), Is.True);
            Assert.That(store.Matches("kratky"), Is.False);
        });
    }

    [Test]
    public void ClosedSetup_HasNoToken_AndAStaleFileIsDeleted()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(TokenFile, "zbyly-token-0123456789abcdef");

        var store = Store();
        store.Initialize(setupOpen: false);

        Assert.Multiple(() =>
        {
            Assert.That(File.Exists(TokenFile), Is.False);
            Assert.That(store.Matches("zbyly-token-0123456789abcdef"), Is.False);
        });
    }

    // Everything an entry says: the rendered message, every property value and the exception text.
    private IEnumerable<string> LogTexts() =>
        _logger.Entries.Select(e => e.Message + "\n" + string.Join("\n", e.Properties.Select(p => $"{p.Key}={p.Value}")) + "\n" + e.Exception);

    [Test]
    public void TheMadeToken_IsInExactlyOneLogEntry_AndMatchingNeverLogsAnything()
    {
        var store = Store();
        store.Initialize(setupOpen: true);
        var written = File.ReadAllText(TokenFile).Trim();
        var entries = _logger.Entries.Count;

        store.Matches(written);
        store.Matches(written + "x");
        store.Matches(null);
        store.Sign("data");

        Assert.Multiple(() =>
        {
            Assert.That(LogTexts().Count(t => t.Contains(written)), Is.EqualTo(1), "the line of the start, nowhere else");
            Assert.That(_logger.Entries, Has.Count.EqualTo(entries), "asking whether a token matches logs nothing");
            Assert.That(_logger.Entries.Single(e => e.Message.Contains(written)).Level, Is.EqualTo(LogLevel.Warning));
        });
    }

    [Test]
    public void TheTokenOfTheEnvironment_OfAnOpenSetup_IsOnlySaidToBeInUse_NeverLogged()
    {
        Store(Configured).Initialize(setupOpen: true);

        var entry = _logger.Entries.Single();
        Assert.Multiple(() =>
        {
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Information));
            Assert.That(entry.Message, Does.Contain("token of the environment").And.Contain("Setup__Token"));
            Assert.That(LogTexts().Any(t => t.Contains(Configured)), Is.False);
            Assert.That(entry.Properties, Is.Empty);
        });
    }

    [Test]
    public void ClosedSetup_LogsNothing_NeitherOfTheEnvironmentNorOfAFile()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(TokenFile, "zbyly-token-0123456789abcdef");

        Store().Initialize(setupOpen: false);
        Store(Configured).Initialize(setupOpen: false);

        Assert.That(_logger.Entries, Is.Empty);
    }

    [Test]
    public void Retire_LogsNothing_AndTheTokenIsNotInAnyEntryAfterTheSetup()
    {
        var store = Store();
        store.Initialize(setupOpen: true);
        var written = File.ReadAllText(TokenFile).Trim();
        var entries = _logger.Entries.Count;

        store.Retire();
        Store().Initialize(setupOpen: false); // the next start of the instance that is set up

        Assert.Multiple(() =>
        {
            Assert.That(_logger.Entries, Has.Count.EqualTo(entries), "nothing was logged after the start of the open setup");
            Assert.That(File.Exists(TokenFile), Is.False);
            Assert.That(_logger.Entries.Skip(entries), Is.Empty);
        });
    }

    [Test]
    public void ClosedSetup_StillKnowsTheTokenOfTheEnvironment()
    {
        var store = Store(Configured);
        store.Initialize(setupOpen: false);

        Assert.That(store.Matches(Configured), Is.True, "it opens nothing while an organizer exists, and is the way in should the setup open again");
    }

    [Test]
    public void Retire_EndsTheTokenAndDeletesItsFile()
    {
        var store = Store();
        store.Initialize(setupOpen: true);
        var written = File.ReadAllText(TokenFile).Trim();

        store.Retire();

        Assert.Multiple(() =>
        {
            Assert.That(store.Matches(written), Is.False);
            Assert.That(File.Exists(TokenFile), Is.False);
            Assert.That(store.Sign("data"), Is.Null);
        });
    }

    [Test]
    public void TokenThatCannotBeSaved_StillWorksUntilTheRestart_AndTheLogSaysSo()
    {
        // The data path is an existing file: nothing can be created in it.
        File.WriteAllText(_folder, "not a folder");
        try
        {
            var store = Store();
            store.Initialize(setupOpen: true);

            var logged = _logger.Entries.Single(e => e.Level == LogLevel.Warning && e.Properties.ContainsKey("SetupToken"));
            Assert.Multiple(() =>
            {
                Assert.That(store.Matches((string)logged.Properties["SetupToken"]!), Is.True);
                Assert.That(_logger.Entries.Any(e => e.Message.Contains("could not be saved")), Is.True);
            });
        }
        finally
        {
            File.Delete(_folder);
        }
    }

    [Test]
    public void Sign_IsBoundToTheTokenAndTheData()
    {
        var store = Store(Configured);
        store.Initialize(setupOpen: true);
        var again = Store(Configured);
        again.Initialize(setupOpen: true);
        var other = Store("druhy-token-z-prostredi-0123456789");
        other.Initialize(setupOpen: true);

        Assert.Multiple(() =>
        {
            Assert.That(store.Sign("a"), Is.EqualTo(again.Sign("a")));
            Assert.That(store.Sign("a"), Is.Not.EqualTo(store.Sign("b")));
            Assert.That(store.Sign("a"), Is.Not.EqualTo(other.Sign("a")));
        });
    }

    [TestCase("", true)]
    [TestCase("kratky", false)]
    [TestCase("0123456789abcde", false)]
    [TestCase("0123456789abcdef", true)]
    public void SettingsValidator_RefusesATokenThatIsTooShortToBeASecret(string token, bool valid)
    {
        var result = new SetupSettingsValidator().Validate(null, new SetupSettings { Token = token });

        Assert.That(result.Succeeded, Is.EqualTo(valid), result.FailureMessage);
        if (!valid)
        {
            Assert.That(result.FailureMessage, Does.Not.Contain(token));
        }
    }
}
