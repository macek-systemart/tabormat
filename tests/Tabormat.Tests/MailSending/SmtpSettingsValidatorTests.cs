using Tabormat.Application.Settings;

namespace Tabormat.Tests.MailSending;

/// <summary>C7: SMTP port 465 means implicit TLS (UseSsl=true), every other port means STARTTLS (UseSsl=false). A server of the instance needs the address of its sender.</summary>
[TestFixture]
public class SmtpSettingsValidatorTests
{
    [TestCase("Production", 465, true, true)]
    [TestCase("Production", 587, false, true)]
    [TestCase("Staging", 25, false, true)]
    [TestCase("Production", 587, true, false, Description = "the default of SmtpSettings: SslOnConnect on a STARTTLS port")]
    [TestCase("Production", 465, false, false, Description = "no TLS on the implicit TLS port")]
    [TestCase("Beta", 2465, true, false)]
    [TestCase("Development", 1025, false, true)]
    [TestCase("Development", 587, true, true, Description = "local environments are not checked")]
    [TestCase("E2E", 1025, false, true)]
    public void PortAndTlsMode_MustMatchOutsideTheLocalEnvironments(string environment, int port, bool useSsl, bool valid)
    {
        var settings = new SmtpSettings { Enabled = true, Host = "smtp.example.cz", Port = port, UseSsl = useSsl, FromEmail = "noreply@example.cz" };

        var result = new SmtpSettingsValidator(environment).Validate(null, settings);

        Assert.That(result.Succeeded, Is.EqualTo(valid), result.FailureMessage);
        if (!valid)
        {
            Assert.That(result.FailureMessage, Does.Contain("Smtp:UseSsl").And.Contain("Smtp:Port"));
        }
    }

    // No default sender: an address of a domain the instance does not own would be refused or land in spam. Checked in the local environments too, where the
    // first e-mail would fail on it otherwise.
    [TestCase("Production")]
    [TestCase("Development")]
    [TestCase("E2E")]
    [TestCase("IntegrationTests")]
    public void SmtpWithAHost_WithoutTheAddressOfTheSender_IsRefusedEverywhere(string environment)
    {
        var settings = new SmtpSettings { Enabled = true, Host = "smtp.example.cz", Port = 465, UseSsl = true, FromEmail = "  " };

        var result = new SmtpSettingsValidator(environment).Validate(null, settings);

        Assert.Multiple(() =>
        {
            Assert.That(result.Failed, Is.True);
            Assert.That(result.FailureMessage, Is.EqualTo(SmtpSettingsValidator.FromEmailRequired));
        });
    }

    [Test]
    public void BothFailures_AreToldTogether()
    {
        var settings = new SmtpSettings { Enabled = true, Host = "smtp.example.cz", Port = 587, UseSsl = true };

        var result = new SmtpSettingsValidator("Production").Validate(null, settings);

        Assert.That(result.Failures!.Count(), Is.EqualTo(2));
        Assert.That(result.FailureMessage, Does.Contain("Smtp:FromEmail").And.Contain("Smtp:UseSsl"));
    }

    [Test]
    public void TheDefaults_HaveNoAddressAndNoNameOfTheSender()
    {
        var settings = new SmtpSettings();

        Assert.That((settings.FromEmail, settings.FromName), Is.EqualTo((string.Empty, string.Empty)), "the name of the sender is the organization of the instance");
    }

    [Test]
    public void DisabledSmtp_IsNotChecked()
    {
        var settings = new SmtpSettings { Enabled = false, Host = "smtp.example.cz", Port = 587, UseSsl = true };

        Assert.That(new SmtpSettingsValidator("Production").Validate(null, settings).Succeeded, Is.True);
    }

    [Test]
    public void SmtpWithoutAHost_IsNotConfigured_AndNotChecked()
    {
        // The box ships without an instance SMTP: the defaults (587 with TLS from the first byte) must not stop the application from starting.
        var settings = new SmtpSettings();

        Assert.Multiple(() =>
        {
            Assert.That(settings.IsConfigured, Is.False);
            Assert.That(new SmtpSettingsValidator("Production").Validate(null, settings).Succeeded, Is.True);
        });
    }
}
