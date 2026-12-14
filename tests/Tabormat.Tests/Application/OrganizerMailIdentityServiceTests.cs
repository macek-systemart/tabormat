using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Application;

/// <summary>
/// The Reply-To of the e-mails an organizer's camp sends (D-097): the contact e-mail of the organizer, or the sender address of the own SMTP
/// server when the organizer chose the own mailbox for the replies. The sender is not decided here (it is the sender of the SMTP server the
/// e-mail goes through).
/// </summary>
[TestFixture]
public class OrganizerMailIdentityServiceTests
{
    private Organizer _organizer = null!;
    private Camp _camp = null!;

    [SetUp]
    public void SetUp()
    {
        _organizer = new Organizer
        {
            Id = Guid.NewGuid(), OrganizationName = "Orlíci Jihlava z. s.", ContactEmail = "info@orlici.example"
        };
        _camp = new Camp { Id = Guid.NewGuid(), OrganizerId = _organizer.Id, Organizer = _organizer, Name = "Letní tábor Slunce" };
    }

    private OrganizerMailIdentityService CreateService(OrganizerMailSettings? mail = null)
    {
        var repository = new Mock<IOrganizerMailSettingsRepository>();
        repository.Setup(r => r.GetReadOnlyByOrganizerIdAsync(_organizer.Id, It.IsAny<CancellationToken>())).ReturnsAsync(mail);
        return new OrganizerMailIdentityService(repository.Object);
    }

    private OrganizerMailSettings VerifiedOwnSmtp() => new()
    {
        OrganizerId = _organizer.Id,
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
    public async Task WithoutMailSettings_RepliesGoToTheContactEmail()
    {
        var identity = await CreateService().GetAsync(_camp);

        Assert.That(identity, Is.EqualTo(new OrganizerMailIdentity("info@orlici.example", "Orlíci Jihlava z. s.") { OrganizerId = _organizer.Id }));
    }

    [Test]
    public async Task ByDefault_EvenWithAnOwnServer_RepliesGoToTheContactEmail()
    {
        var identity = await CreateService(VerifiedOwnSmtp()).GetAsync(_camp);

        Assert.That(identity.ReplyTo, Is.EqualTo("info@orlici.example"));
        Assert.That(identity.ReplyToName, Is.EqualTo("Orlíci Jihlava z. s."));
    }

    [Test]
    public async Task CampWithoutALoadedOrganizer_HasNoIdentity()
    {
        _camp.Organizer = null!;

        var identity = await CreateService().GetAsync(_camp);

        Assert.That(identity, Is.EqualTo(new OrganizerMailIdentity(null, null)));
    }

    [Test]
    public async Task NoCamp_HasNoIdentity()
    {
        var identity = await CreateService().GetAsync(null);

        Assert.That(identity, Is.EqualTo(new OrganizerMailIdentity(null, null)));
        Assert.That(identity.OrganizerId, Is.Null);
    }

    // The own SMTP server is not decided here: the e-mail carries the organizer and the dispatcher takes the server from the settings when it sends.
    [Test]
    public async Task EveryIdentityOfAnOrganizer_CarriesTheOrganizer_WhateverTheSendingSettings()
    {
        var verified = await CreateService(VerifiedOwnSmtp()).GetAsync(_camp);
        var untested = VerifiedOwnSmtp();
        untested.VerifiedAt = null;
        var notVerified = await CreateService(untested).GetAsync(_camp);
        var none = await CreateService().GetAsync(_camp);

        Assert.Multiple(() =>
        {
            Assert.That(verified.OrganizerId, Is.EqualTo(_organizer.Id));
            Assert.That(notVerified.OrganizerId, Is.EqualTo(_organizer.Id));
            Assert.That(none.OrganizerId, Is.EqualTo(_organizer.Id));
        });
    }

    [Test]
    public async Task RepliesToTheOwnMailbox_GoToTheSenderAddressOfTheOwnServer()
    {
        var mail = VerifiedOwnSmtp();
        mail.ReplyMode = MailReplyMode.OwnMailbox;

        var identity = await CreateService(mail).GetAsync(_camp);

        Assert.That(identity.ReplyTo, Is.EqualTo("tabor@orlici.example"));
        Assert.That(identity.ReplyToName, Is.EqualTo("Orlíci Jihlava z. s."));
    }

    [Test]
    public async Task RepliesToTheOwnMailbox_TheSavedSenderAddressIsTrimmed()
    {
        var mail = VerifiedOwnSmtp();
        mail.ReplyMode = MailReplyMode.OwnMailbox;
        mail.OwnFromEmail = "  tabor@orlici.example ";

        var identity = await CreateService(mail).GetAsync(_camp);

        Assert.That(identity.ReplyTo, Is.EqualTo("tabor@orlici.example"));
    }

    [Test]
    public async Task RepliesToTheOwnMailbox_WithoutAnOwnAddress_GoToTheContactEmail()
    {
        var mail = new OrganizerMailSettings { OrganizerId = _organizer.Id, ReplyMode = MailReplyMode.OwnMailbox };

        var identity = await CreateService(mail).GetAsync(_camp);

        Assert.That(identity.ReplyTo, Is.EqualTo("info@orlici.example"));
    }

    [Test]
    public async Task RepliesToTheContactEmail_KeepTheContactEmail_WhenAnOwnAddressIsSaved()
    {
        var mail = VerifiedOwnSmtp();
        mail.ReplyMode = MailReplyMode.ContactEmail;

        var identity = await CreateService(mail).GetAsync(_camp);

        Assert.That(identity.ReplyTo, Is.EqualTo("info@orlici.example"));
    }

    [Test]
    public async Task TheSettingsAreReadOncePerOrganizer_ABulkEmailBuildsManyIdentities()
    {
        var repository = new Mock<IOrganizerMailSettingsRepository>();
        repository.Setup(r => r.GetReadOnlyByOrganizerIdAsync(_organizer.Id, It.IsAny<CancellationToken>())).ReturnsAsync(VerifiedOwnSmtp());
        var service = new OrganizerMailIdentityService(repository.Object);

        await service.GetAsync(_camp);
        await service.GetAsync(_camp);
        await service.GetForOrganizerAsync(_organizer);

        repository.Verify(r => r.GetReadOnlyByOrganizerIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    // ==================== e-mails about no camp (a reply from the mailbox to an unassigned e-mail, D-098) ====================

    [Test]
    public async Task ForTheOrganizer_RepliesGoToTheContactEmail()
    {
        var identity = await CreateService().GetForOrganizerAsync(_organizer);

        Assert.That(identity, Is.EqualTo(new OrganizerMailIdentity("info@orlici.example", "Orlíci Jihlava z. s.") { OrganizerId = _organizer.Id }));
    }

    [Test]
    public async Task ForTheOrganizer_TheChoicesOfD097Apply_OwnMailbox()
    {
        var mail = VerifiedOwnSmtp();
        mail.ReplyMode = MailReplyMode.OwnMailbox;

        var identity = await CreateService(mail).GetForOrganizerAsync(_organizer);

        Assert.Multiple(() =>
        {
            Assert.That(identity.ReplyTo, Is.EqualTo("tabor@orlici.example"));
            Assert.That(identity.OrganizerId, Is.EqualTo(_organizer.Id));
        });
    }
}
