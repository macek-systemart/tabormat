using Microsoft.Extensions.Options;
using Tabormat.Application.Settings;

namespace Tabormat.Tests.Application;

[TestFixture]
public class MailProcessingSettingsValidatorTests
{
    private static ValidateOptionsResult Validate(MailProcessingSettings settings) =>
        new MailProcessingSettingsValidator().Validate(null, settings);

    private static string Message(ValidateOptionsResult result) => string.Join(" | ", result.Failures ?? []);

    [Test]
    public void Defaults_AreValid()
    {
        Assert.That(Validate(new MailProcessingSettings()).Succeeded, Is.True);
    }

    // The values of D-096; a change of a default is a decision, not an accident.
    [Test]
    public void DefaultsAreTheDocumentedOnes()
    {
        var settings = new MailProcessingSettings();

        Assert.Multiple(() =>
        {
            Assert.That(
                (settings.PollIntervalSeconds, settings.BatchSize, settings.MaxAttempts, settings.RetryDelaySeconds, settings.StuckAfterMinutes),
                Is.EqualTo((10, 20, 5, 60, 10)));
            Assert.That(
                (settings.MaxParts, settings.MaxDepth, settings.MaxHeaders, settings.MaxHeaderLength, settings.MaxTextChars, settings.MaxHtmlChars),
                Is.EqualTo((500, 20, 5_000, 65_536, 500_000, 1_000_000)));
            Assert.That(settings.SystemDomains, Is.Empty);
        });
    }

    [Test]
    public void Limits_AreTheOnesOfTheSettings()
    {
        var settings = new MailProcessingSettings { MaxParts = 7, MaxDepth = 3, MaxHeaders = 11, MaxHeaderLength = 2_048, MaxTextChars = 1_500, MaxHtmlChars = 2_500 };

        Assert.That(settings.Limits, Is.EqualTo(new Tabormat.Application.Services.InboundMail.InboundMailLimits(7, 3, 11, 2_048, 1_500, 2_500)));
    }

    [TestCase(nameof(MailProcessingSettings.PollIntervalSeconds), 0)]
    [TestCase(nameof(MailProcessingSettings.PollIntervalSeconds), 3_601)]
    [TestCase(nameof(MailProcessingSettings.BatchSize), 0)]
    [TestCase(nameof(MailProcessingSettings.BatchSize), 1_001)]
    [TestCase(nameof(MailProcessingSettings.MaxAttempts), 0)]
    [TestCase(nameof(MailProcessingSettings.RetryDelaySeconds), 0)]
    [TestCase(nameof(MailProcessingSettings.StuckAfterMinutes), 0)]
    [TestCase(nameof(MailProcessingSettings.MaxParts), 0)]
    [TestCase(nameof(MailProcessingSettings.MaxParts), -5)]
    [TestCase(nameof(MailProcessingSettings.MaxDepth), 0)]
    [TestCase(nameof(MailProcessingSettings.MaxDepth), 101)]
    [TestCase(nameof(MailProcessingSettings.MaxHeaders), 0)]
    [TestCase(nameof(MailProcessingSettings.MaxHeaderLength), 100)]
    [TestCase(nameof(MailProcessingSettings.MaxTextChars), 10)]
    [TestCase(nameof(MailProcessingSettings.MaxHtmlChars), 10)]
    public void ANumberOutOfItsRange_IsRejected_NamingTheKeyAndTheVariable(string key, int value)
    {
        var settings = new MailProcessingSettings();
        typeof(MailProcessingSettings).GetProperty(key)!.SetValue(settings, value);

        var result = Validate(settings);

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.False);
            Assert.That(Message(result), Does.Contain($"MailProcessing:{key}").And.Contain($"MailProcessing__{key}"));
        });
    }

    [Test]
    public void SeveralWrongKeys_AreAllNamed()
    {
        var result = Validate(new MailProcessingSettings { BatchSize = 0, MaxAttempts = 0 });

        Assert.That(result.Failures!.Count(), Is.EqualTo(2));
    }

    [Test]
    public void SystemDomains_MustBeDomainNames_ButABlankEntryIsNotOne()
    {
        var valid = Validate(new MailProcessingSettings { SystemDomains = ["tabormat.cz", " Mail.Tabormat.cz. ", ""] });
        var invalid = Validate(new MailProcessingSettings { SystemDomains = ["tabormat.cz", "not a domain", "http://x.test"] });

        Assert.Multiple(() =>
        {
            Assert.That(valid.Succeeded, Is.True, "an environment variable left empty is not a domain");
            Assert.That(invalid.Succeeded, Is.False);
            Assert.That(Message(invalid), Does.Contain("not a domain").And.Contain("MailProcessing:SystemDomains"));
        });
    }

    // The system domains are looked at as a domain name: what is not one is refused at start, with the key and the variable to set.
    [TestCase("tabormat.cz", true)]
    [TestCase("Tabormat.CZ", true)]
    [TestCase("mail.staging.tabormat.cz", true)]
    [TestCase("tabormat.localhost", true)]
    [TestCase("tabormat.test", true)]
    [TestCase("xn--tabormat-6db.cz", true)]
    [TestCase("tabormat.cz.", true, Description = "the dot of the absolute form is trimmed, as the domains are normalized")]
    [TestCase("tabormat", false, Description = "a single label")]
    [TestCase("https://tabormat.cz", false)]
    [TestCase("tabormat.cz:25", false)]
    [TestCase("tabormat.cz/", false)]
    [TestCase("@tabormat.cz", false)]
    [TestCase("tabor mat.cz", false)]
    [TestCase("tabormat..cz", false)]
    [TestCase(".tabormat.cz", false)]
    [TestCase("-tabormat.cz", false)]
    [TestCase("tabormat-.cz", false)]
    [TestCase("tabor_mat.cz", false)]
    [TestCase("192.168.1.10", false, Description = "an IP address is not a domain")]
    [TestCase("tábormat.cz", false, Description = "IDN in the Unicode form: the DNS name is the xn-- one")]
    public void SystemDomain_MustBeADnsHostName(string domain, bool valid)
    {
        var result = Validate(new MailProcessingSettings { SystemDomains = [domain] });

        Assert.That(result.Succeeded, Is.EqualTo(valid), Message(result));
        if (!valid)
        {
            Assert.That(Message(result), Does.Contain("MailProcessing:SystemDomains").And.Contain("MailProcessing__SystemDomains__0"));
        }
    }

    [Test]
    public void SystemDomain_LabelOver63Characters_Or_NameOver253_IsRefused()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Validate(new MailProcessingSettings { SystemDomains = [new string('a', 63) + ".cz"] }).Succeeded, Is.True);
            Assert.That(Validate(new MailProcessingSettings { SystemDomains = [new string('a', 64) + ".cz"] }).Succeeded, Is.False);
            Assert.That(Validate(new MailProcessingSettings { SystemDomains = [string.Join('.', Enumerable.Repeat(new string('a', 60), 5))] }).Succeeded, Is.False);
        });
    }

    [Test]
    public void NormalizedSystemDomains_AreLowerCase_Trimmed_WithoutBlanksAndDuplicates()
    {
        var settings = new MailProcessingSettings { SystemDomains = [" Tabormat.CZ ", "tabormat.cz", "", "Mail.Tabormat.cz."] };

        Assert.That(settings.NormalizedSystemDomains(), Is.EqualTo(new[] { "tabormat.cz", "mail.tabormat.cz" }));
    }
}
