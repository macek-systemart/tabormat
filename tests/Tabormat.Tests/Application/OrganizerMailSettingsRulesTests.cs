using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Application;

/// <summary>
/// The own SMTP server of an organizer as the dispatcher connects to it (D-095): <see cref="OrganizerMailSettingsRules.ToTransport"/> decides from the
/// stored settings, when an e-mail is sent, whether the server is used and what is handed to the sender (the encrypted password, never the password).
/// </summary>
[TestFixture]
public class OrganizerMailSettingsRulesTests
{
    private const string OrganizationName = "Orlíci Jihlava z. s.";

    private static OrganizerMailSettings VerifiedOwnSmtp() => new()
    {
        OrganizerId = Guid.NewGuid(),
        Host = "smtp.orlici.example",
        Port = 465,
        Security = OwnSmtpSecurity.SslOnConnect,
        Username = "tabor@orlici.example",
        PasswordCipher = "v1.k.n.c.t",
        OwnFromEmail = "tabor@orlici.example",
        OwnFromName = "Tábor Slunce",
        VerifiedAt = new DateTime(2026, 12, 2, 9, 0, 0, DateTimeKind.Utc)
    };

    [Test]
    public void AVerifiedOwnServer_IsHandedOverWithTheCipherAndNothingElseOfThePassword()
    {
        var transport = OrganizerMailSettingsRules.ToTransport(VerifiedOwnSmtp(), OrganizationName);

        Assert.That(transport, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(transport!.Host, Is.EqualTo("smtp.orlici.example"));
            Assert.That(transport.Port, Is.EqualTo(465));
            Assert.That(transport.Security, Is.EqualTo(EmailTransportSecurity.SslOnConnect));
            Assert.That(transport.Username, Is.EqualTo("tabor@orlici.example"));
            Assert.That(transport.PasswordCipher, Is.EqualTo("v1.k.n.c.t"));
            Assert.That(transport.FromEmail, Is.EqualTo("tabor@orlici.example"));
            Assert.That(transport.FromName, Is.EqualTo("Tábor Slunce"));
        });
    }

    [Test]
    public void WithoutASenderName_TheOrganizationIsTheName()
    {
        var mail = VerifiedOwnSmtp();
        mail.OwnFromName = null;

        Assert.That(OrganizerMailSettingsRules.ToTransport(mail, OrganizationName)!.FromName, Is.EqualTo(OrganizationName));
    }

    [Test]
    public void ALongSenderName_IsCutOffToTheMaximumLength()
    {
        var mail = VerifiedOwnSmtp();
        mail.OwnFromName = new string('a', 300);

        Assert.That(OrganizerMailSettingsRules.ToTransport(mail, OrganizationName)!.FromName, Is.EqualTo(new string('a', OrganizerMailIdentityService.MaxFromNameLength)));
    }

    [Test]
    public void AStartTlsServer_IsStartTls()
    {
        var mail = VerifiedOwnSmtp();
        mail.Security = OwnSmtpSecurity.StartTls;

        Assert.That(OrganizerMailSettingsRules.ToTransport(mail, OrganizationName)!.Security, Is.EqualTo(EmailTransportSecurity.StartTls));
    }

    [Test]
    public void AServerWithoutALogin_HasNoCredentials()
    {
        var mail = VerifiedOwnSmtp();
        mail.Username = null;
        mail.PasswordCipher = null;

        var transport = OrganizerMailSettingsRules.ToTransport(mail, OrganizationName)!;

        Assert.That((transport.Username, transport.PasswordCipher), Is.EqualTo((string.Empty, string.Empty)));
    }

    [Test]
    public void AServerThatWasNotVerified_IsNotUsed()
    {
        var mail = VerifiedOwnSmtp();
        mail.VerifiedAt = null;

        Assert.That(OrganizerMailSettingsRules.ToTransport(mail, OrganizationName), Is.Null);
    }

    // The own server is in use when it is saved with everything it needs and verified; there is no other switch (a row without a host has no own server).
    [Test]
    public void AVerifiedServer_IsUsed_WithoutAnyOtherChoice()
    {
        Assert.That(OrganizerMailSettingsRules.UsesOwnSmtp(VerifiedOwnSmtp()), Is.True);
    }

    [Test]
    public void ARowWithoutAServer_IsNotUsed_EvenWhenItWasVerifiedBefore()
    {
        var mail = VerifiedOwnSmtp();
        mail.Host = null;
        mail.Port = null;

        Assert.Multiple(() =>
        {
            Assert.That(OrganizerMailSettingsRules.UsesOwnSmtp(mail), Is.False);
            Assert.That(OrganizerMailSettingsRules.ToTransport(mail, OrganizationName), Is.Null);
        });
    }

    [Test]
    public void AServerWithoutAPort_IsNotUsed()
    {
        var mail = VerifiedOwnSmtp();
        mail.Port = null;

        Assert.That(OrganizerMailSettingsRules.UsesOwnSmtp(mail), Is.False);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void AServerWithoutASenderAddress_IsNotUsed(string? ownFromEmail)
    {
        var mail = VerifiedOwnSmtp();
        mail.OwnFromEmail = ownFromEmail;

        Assert.Multiple(() =>
        {
            Assert.That(OrganizerMailSettingsRules.UsesOwnSmtp(mail), Is.False);
            Assert.That(OrganizerMailSettingsRules.ToTransport(mail, OrganizationName), Is.Null);
        });
    }

    [Test]
    public void ALoginWithoutAStoredPassword_IsNotUsed()
    {
        var mail = VerifiedOwnSmtp();
        mail.PasswordCipher = null;

        Assert.That(OrganizerMailSettingsRules.ToTransport(mail, OrganizationName), Is.Null);
    }
}
