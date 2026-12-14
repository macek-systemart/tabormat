using Tabormat.Application.Settings;

namespace Tabormat.Tests.Infrastructure.MailboxPolling;

/// <summary>The settings of the download of the organizers' mailboxes (E5, D-100): the wait after a failure and the check at start.</summary>
[TestFixture]
public class MailboxPollingSettingsTests
{
    private static MailboxPollingSettings Settings(int intervalSeconds = 300, int maxBackoffSeconds = 1800) => new()
    {
        Interval = TimeSpan.FromSeconds(intervalSeconds),
        MaxBackoff = TimeSpan.FromSeconds(maxBackoffSeconds)
    };

    [Test]
    public void TheDefaults_AreValid()
    {
        var result = new MailboxPollingSettingsValidator().Validate(null, new MailboxPollingSettings());

        Assert.That(result.Succeeded, Is.True);
    }

    // 5 min, then doubled with each failure in a row, up to 30 min.
    [TestCase(0, 300)]
    [TestCase(-1, 300)]
    [TestCase(1, 300)]
    [TestCase(2, 600)]
    [TestCase(3, 1200)]
    [TestCase(4, 1800)]
    [TestCase(5, 1800)]
    [TestCase(9, 1800)]
    [TestCase(1_000_000, 1800)]
    public void TheWaitAfterAFailure_DoublesFromTheInterval_UpToTheCap(int failures, int expectedSeconds)
    {
        Assert.That(Settings().DelayAfter(failures), Is.EqualTo(TimeSpan.FromSeconds(expectedSeconds)));
    }

    [Test]
    public void ACapShorterThanTheInterval_NeverMakesTheWaitShorterThanTheInterval()
    {
        var settings = Settings(intervalSeconds: 600, maxBackoffSeconds: 60);

        Assert.Multiple(() =>
        {
            Assert.That(settings.DelayAfter(1), Is.EqualTo(TimeSpan.FromSeconds(600)));
            Assert.That(settings.DelayAfter(5), Is.EqualTo(TimeSpan.FromSeconds(600)));
        });
    }

    [Test]
    public void TheLease_HoldsTheMailboxForTheRoundPlusAMargin()
    {
        var settings = new MailboxPollingSettings { RoundTimeoutSeconds = 120 };

        Assert.That(settings.LeaseDuration, Is.EqualTo(TimeSpan.FromSeconds(180)));
    }

    private static IEnumerable<TestCaseData> WrongValues()
    {
        yield return new TestCaseData(new MailboxPollingSettings { Interval = TimeSpan.Zero }, "Interval");
        yield return new TestCaseData(new MailboxPollingSettings { Interval = TimeSpan.FromDays(2) }, "Interval");
        yield return new TestCaseData(new MailboxPollingSettings { MaxBackoff = TimeSpan.Zero }, "MaxBackoff");
        yield return new TestCaseData(new MailboxPollingSettings { ConnectTimeoutSeconds = 0 }, "ConnectTimeoutSeconds");
        yield return new TestCaseData(new MailboxPollingSettings { RoundTimeoutSeconds = 4 }, "RoundTimeoutSeconds");
        yield return new TestCaseData(new MailboxPollingSettings { MaxMessagesPerRound = 0 }, "MaxMessagesPerRound");
        yield return new TestCaseData(new MailboxPollingSettings { MaxMessagesPerRound = 1_001 }, "MaxMessagesPerRound");
        yield return new TestCaseData(new MailboxPollingSettings { MaxConsecutiveFailures = 0 }, "MaxConsecutiveFailures");
        yield return new TestCaseData(new MailboxPollingSettings { MaxConcurrency = 0 }, "MaxConcurrency");
        yield return new TestCaseData(new MailboxPollingSettings { MaxConcurrency = 65 }, "MaxConcurrency");
        yield return new TestCaseData(new MailboxPollingSettings { Pop3MaxMessages = 99 }, "Pop3MaxMessages");
        yield return new TestCaseData(new MailboxPollingSettings { Pop3ForgetAfter = TimeSpan.Zero }, "Pop3ForgetAfter");
        yield return new TestCaseData(new MailboxPollingSettings { Pop3ForgetAfter = TimeSpan.FromDays(400) }, "Pop3ForgetAfter");
        yield return new TestCaseData(new MailboxPollingSettings { ConnectTimeoutSeconds = 200, RoundTimeoutSeconds = 100 }, "ConnectTimeoutSeconds");
        yield return new TestCaseData(new MailboxPollingSettings { MaxMessageSizeMB = 0 }, "MaxMessageSizeMB");
        yield return new TestCaseData(new MailboxPollingSettings { MaxMessageSizeMB = 101 }, "MaxMessageSizeMB");
    }

    [TestCaseSource(nameof(WrongValues))]
    public void AWrongValue_FailsTheStart_WithTheNameOfTheKey(MailboxPollingSettings settings, string key)
    {
        var result = new MailboxPollingSettingsValidator().Validate(null, settings);

        Assert.Multiple(() =>
        {
            Assert.That(result.Failed, Is.True);
            Assert.That(result.Failures, Has.Some.Contain($"MailboxPolling:{key}"));
        });
    }

    [Test]
    public void TheMessageSizeLimit_IsTwentyFiveMegabytesByDefault_AndTheBytesAreWhatTheDownloadCuts()
    {
        Assert.Multiple(() =>
        {
            Assert.That(new MailboxPollingSettings().MaxMessageSizeMB, Is.EqualTo(25));
            Assert.That(new MailboxPollingSettings().MaxMessageSizeBytes, Is.EqualTo(25L * 1024 * 1024));
            Assert.That(new MailboxPollingSettings { MaxMessageSizeMB = MailboxPollingSettings.MaxMessageSizeMBLimit }.MaxMessageSizeBytes, Is.EqualTo(100L * 1024 * 1024));
        });
    }

    // A message is held in memory whole: the size limit times the mailboxes downloaded at once is the worst case of the memory it takes.
    [TestCase(100, 10, true, Description = "1000 MB, under the cap")]
    [TestCase(100, 11, false, Description = "1100 MB")]
    [TestCase(64, 16, true, Description = "exactly 1024 MB")]
    [TestCase(65, 16, false)]
    [TestCase(1, 64, true)]
    public void TheSizeLimitTimesTheConcurrency_IsCappedByTheMemoryOfTheDownload(int sizeMb, int concurrency, bool valid)
    {
        var result = new MailboxPollingSettingsValidator().Validate(null, new MailboxPollingSettings { MaxMessageSizeMB = sizeMb, MaxConcurrency = concurrency });

        var message = string.Join(' ', result.Failures ?? []);
        Assert.That(result.Succeeded, Is.EqualTo(valid), message);
        if (!valid)
        {
            Assert.That(message, Does.Contain("MailboxPolling__MaxMessageSizeMB").And.Contain("MailboxPolling__MaxConcurrency"));
        }
    }

    [Test]
    public void ASizeLimitOutOfRange_IsOneFailure_NotAlsoACapFailure()
    {
        var result = new MailboxPollingSettingsValidator().Validate(null, new MailboxPollingSettings { MaxMessageSizeMB = 0, MaxConcurrency = 64 });

        Assert.That(result.Failures, Has.Exactly(1).Items);
    }

    [Test]
    public void AWrongInterval_NamesTheEnvironmentVariable()
    {
        var result = new MailboxPollingSettingsValidator().Validate(null, new MailboxPollingSettings { Interval = TimeSpan.Zero });

        Assert.That(result.Failures, Has.Some.Contain("MailboxPolling__Interval"));
    }
}
