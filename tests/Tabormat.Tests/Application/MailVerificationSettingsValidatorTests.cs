using Microsoft.Extensions.Options;
using Tabormat.Application.Settings;

namespace Tabormat.Tests.Application;

[TestFixture]
public class MailVerificationSettingsValidatorTests
{
    private static ValidateOptionsResult Validate(MailVerificationSettings settings) =>
        new MailVerificationSettingsValidator().Validate(null, settings);

    private static string Message(ValidateOptionsResult result) => string.Join(" | ", result.Failures ?? []);

    [Test]
    public void Defaults_AreValid()
    {
        Assert.That(Validate(new MailVerificationSettings()).Succeeded, Is.True);
    }

    [Test]
    public void DefaultsAreTheDocumentedOnes()
    {
        var settings = new MailVerificationSettings();

        Assert.That(
            (settings.Enabled, settings.DnsServers, settings.DnsQueryTimeoutSeconds, settings.SpfTimeoutSeconds, settings.TotalTimeoutSeconds, settings.DnsCacheMinutes),
            Is.EqualTo((true, Array.Empty<string>(), 2, 5, 10, 5)));
    }

    [TestCase("1.1.1.1")]
    [TestCase("2606:4700:4700::1111")]
    public void DnsServer_IpAddress_IsValid(string server)
    {
        Assert.That(Validate(new MailVerificationSettings { DnsServers = [server] }).Succeeded, Is.True);
    }

    [TestCase("dns.example.test")]
    [TestCase("1.1.1.1:53")]
    [TestCase("")]
    public void DnsServer_NotAnIpAddress_IsRejected_NamingTheKey(string server)
    {
        var result = Validate(new MailVerificationSettings { DnsServers = ["1.1.1.1", server] });

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.False);
            Assert.That(Message(result), Does.Contain("MailVerification:DnsServers:1"));
        });
    }

    [TestCase(nameof(MailVerificationSettings.DnsQueryTimeoutSeconds))]
    [TestCase(nameof(MailVerificationSettings.SpfTimeoutSeconds))]
    [TestCase(nameof(MailVerificationSettings.TotalTimeoutSeconds))]
    [TestCase(nameof(MailVerificationSettings.DnsCacheMinutes))]
    public void NonPositiveNumber_IsRejected_NamingTheKey(string key)
    {
        var settings = new MailVerificationSettings();
        typeof(MailVerificationSettings).GetProperty(key)!.SetValue(settings, 0);

        var result = Validate(settings);

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.False);
            Assert.That(Message(result), Does.Contain($"MailVerification:{key} musí být aspoň 1"));
        });
    }

    [Test]
    public void EveryWrongKeyIsNamed()
    {
        var result = Validate(new MailVerificationSettings { DnsServers = ["nope"], SpfTimeoutSeconds = -1, TotalTimeoutSeconds = 0 });

        Assert.Multiple(() =>
        {
            Assert.That(Message(result), Does.Contain("MailVerification:DnsServers:0"));
            Assert.That(Message(result), Does.Contain("MailVerification:SpfTimeoutSeconds"));
            Assert.That(Message(result), Does.Contain("MailVerification:TotalTimeoutSeconds"));
            Assert.That(Message(result), Does.Not.Contain("DnsQueryTimeoutSeconds"));
        });
    }

    // Disabled: nothing is asked, so a wrong server is not a reason to refuse to start... but it is still config nobody wants to find later.
    [Test]
    public void BadValues_AreRejectedEvenWhenDisabled()
    {
        Assert.That(Validate(new MailVerificationSettings { Enabled = false, DnsServers = ["nope"] }).Succeeded, Is.False);
    }
}
