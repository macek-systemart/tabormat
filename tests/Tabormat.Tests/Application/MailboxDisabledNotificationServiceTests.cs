using Microsoft.EntityFrameworkCore;
using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

/// <summary>
/// The notification to the organizer that the platform switched off the download of his own mailbox (B-265, D-103): what it says (the kind of the failure and
/// the way to the settings of the mail, nothing of the server, the user, the password or of what the server answered), whom it goes to, the headers that keep
/// it out of the mailbox, and that a mail that cannot be queued or rendered does not turn into an exception that would undo the switch-off.
/// </summary>
[TestFixture]
public class MailboxDisabledNotificationServiceTests
{
    private const string SettingsUrl = "https://app.tabormat.test/organizer/mail-settings";
    private const string ServerSecret = "imap.victim.example";

    private InboxFixture _f = null!;
    private List<EmailMessage> _queued = null!;
    private List<Dictionary<string, string>> _rendered = null!;
    private bool _outboxAccepts;
    private bool _templateExists;
    private MailboxDisabledNotificationService _service = null!;

    [SetUp]
    public async Task SetUp()
    {
        _f = new InboxFixture();
        await _f.InitializeAsync();
        _queued = [];
        _rendered = [];
        _outboxAccepts = true;
        _templateExists = true;

        var renderer = new Mock<IEmailTemplateRenderer>();
        renderer.Setup(r => r.RenderAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string code, Guid campId, Dictionary<string, string> variables, CancellationToken _) =>
            {
                Assert.That(code, Is.EqualTo(MailboxDisabledNotificationService.TemplateCode));
                Assert.That(campId, Is.EqualTo(Guid.Empty), "an account e-mail has no camp, so no camp template");
                _rendered.Add(variables);
                return _templateExists
                    ? ((RenderedEmailResponse?)new RenderedEmailResponse
                    {
                        Subject = "Tabormat – vypnuli jsme stahování pošty z vaší schránky",
                        Body = $"<p>{variables["failureTitle"]}. {variables["failureAdvice"]} {variables["settingsUrl"]}</p>"
                    }, (string?)null, 200)
                    : ((RenderedEmailResponse?)null, "Šablona nenalezena.", 404);
            });
        renderer.Setup(r => r.BuildOrganizerMailSettingsUrl()).Returns(SettingsUrl);

        var queue = new Mock<IEmailQueueService>();
        queue.Setup(q => q.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((EmailMessage message, CancellationToken _) =>
            {
                _queued.Add(message);
                return _outboxAccepts;
            });

        _service = new MailboxDisabledNotificationService(new OrganizerRepository(_f.Db.Context), renderer.Object, queue.Object);
    }

    [TearDown]
    public void TearDown() => _f.Dispose();

    [Test]
    public async Task TheContactEmail_GetsTheKindOfTheFailureAndTheWayToTheSettings_FromThePlatform()
    {
        var outcome = await _service.NotifyDisabledAsync(_f.OrganizerId, MailboxFailureCategories.AuthenticationFailed);

        Assert.That(outcome, Is.EqualTo(MailboxDisabledNotificationOutcome.Sent));
        var message = _queued.Single();
        var expected = MailboxFailureText.For(MailboxFailureCategories.AuthenticationFailed);
        Assert.Multiple(() =>
        {
            Assert.That(message.To, Is.EqualTo("info@orlici.example"));
            Assert.That(message.TemplateCode, Is.EqualTo(MailboxDisabledNotificationService.TemplateCode));
            Assert.That((message.OrganizerId, message.NoticeToOrganizerId), Is.EqualTo(((Guid?)null, (Guid?)_f.OrganizerId)), "a system e-mail that says whose it is");
            Assert.That(message.ReplyTo, Is.Null, "the platform's own message: nobody is meant to answer it");
            Assert.That(message.ReplyToName, Is.Null);
            Assert.That(message.Transport, Is.Null, "never through the organizer's own server: it has just failed to deliver mail to the platform");
            Assert.That(message.Headers, Is.EquivalentTo(new Dictionary<string, string>
            {
                ["Auto-Submitted"] = "auto-generated",
                [InboundMailRules.NotificationHeader] = "mailbox-disabled"
            }), "the loop guard of the download drops a message that carries the header");
            Assert.That(message.Attachments, Is.Empty);
            Assert.That(_rendered.Single(), Is.EquivalentTo(new Dictionary<string, string>
            {
                ["organizerName"] = "Orlíci Jihlava z. s.",
                ["failureTitle"] = expected.Title,
                ["failureAdvice"] = expected.Advice,
                ["settingsUrl"] = SettingsUrl
            }), "the category's words and the link are all the template gets");
        });
    }

    [Test]
    public async Task NothingOfTheServerOrTheMailbox_IsInTheEmail()
    {
        // The mailbox of the organizer is in the database with its host, user and folder; the service is given the category only, so none of it can get into
        // the e-mail, and the words are ours whatever the server said.
        var now = InboxFixture.Now;
        _f.Db.Context.OrganizerMailboxes.Add(new Tabormat.Domain.Entities.OrganizerMailbox
        {
            Id = Guid.NewGuid(), OrganizerId = _f.OrganizerId, Host = ServerSecret, Port = 993, Username = "tabor-secret-user", Folder = "SecretFolder",
            PasswordCipher = "secret-cipher", Enabled = false, DisabledReason = MailboxDisabledReasons.TooManyFailures,
            LastErrorCategory = MailboxFailureCategories.ConnectionFailed, ConsecutiveFailures = 10, CreatedAt = now, UpdatedAt = now,
        });
        await _f.Db.Context.SaveChangesAsync();

        await _service.NotifyDisabledAsync(_f.OrganizerId, MailboxFailureCategories.ConnectionFailed);

        var message = _queued.Single();
        var everything = message.Subject + message.Body + message.To + message.ToName + string.Concat(_rendered.Single().Values);
        Assert.Multiple(() =>
        {
            Assert.That(everything, Does.Not.Contain(ServerSecret).And.Not.Contain("secret").And.Not.Contain("SecretFolder").And.Not.Contain("tabor-secret-user"));
            Assert.That(everything, Does.Contain(MailboxFailureText.For(MailboxFailureCategories.ConnectionFailed).Title));
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("ACategoryOfANewerServer")]
    public async Task ACategoryThatIsMissingOrUnknown_GetsTheGeneralText(string? category)
    {
        var outcome = await _service.NotifyDisabledAsync(_f.OrganizerId, category);

        Assert.Multiple(() =>
        {
            Assert.That(outcome, Is.EqualTo(MailboxDisabledNotificationOutcome.Sent));
            Assert.That(_rendered.Single()["failureTitle"], Is.EqualTo(MailboxFailureText.For(null).Title));
        });
    }

    [Test]
    public async Task ATemplateThatIsMissing_DoesNotLoseTheNotification()
    {
        _templateExists = false;

        var outcome = await _service.NotifyDisabledAsync(_f.OrganizerId, MailboxFailureCategories.TlsFailed);

        Assert.That(outcome, Is.EqualTo(MailboxDisabledNotificationOutcome.Sent));
        var message = _queued.Single();
        Assert.Multiple(() =>
        {
            Assert.That(message.Subject, Is.Not.Empty);
            Assert.That(message.Body, Does.Contain(MailboxFailureText.For(MailboxFailureCategories.TlsFailed).Title).And.Contain(SettingsUrl));
        });
    }

    [Test]
    public async Task ItIsOperational_TheSwitchForNewMailNotificationsDoesNotApplyAndNoSettingsRowIsNeeded()
    {
        // The service does not even read the settings of the mail: it takes only the organizer (and so cannot create the row of the settings for the organizer
        // who never saved any, as the notification about new mail does).
        var outcome = await _service.NotifyDisabledAsync(_f.OrganizerId, MailboxFailureCategories.Timeout);

        Assert.That(outcome, Is.EqualTo(MailboxDisabledNotificationOutcome.Sent));
        Assert.That(await _f.Db.Context.Set<Tabormat.Domain.Entities.OrganizerMailSettings>().CountAsync(), Is.Zero);
    }

    [Test]
    public async Task WhenTheOutboxDoesNotTakeIt_ItIsSaid_AndNothingIsThrown()
    {
        _outboxAccepts = false;

        var outcome = await _service.NotifyDisabledAsync(_f.OrganizerId, MailboxFailureCategories.Timeout);

        Assert.That(outcome, Is.EqualTo(MailboxDisabledNotificationOutcome.NotQueued));
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("info@orlici.example\r\nBcc: obet@example.test")]
    public async Task AContactEmailThatIsNotAnAddress_GetsNothing(string contactEmail)
    {
        var organizer = await _f.Db.Context.Organizers.SingleAsync(o => o.Id == _f.OrganizerId);
        organizer.ContactEmail = contactEmail;
        await _f.Db.Context.SaveChangesAsync();

        var outcome = await _service.NotifyDisabledAsync(_f.OrganizerId, MailboxFailureCategories.Timeout);

        Assert.Multiple(() =>
        {
            Assert.That(outcome, Is.EqualTo(MailboxDisabledNotificationOutcome.NoRecipient));
            Assert.That(_queued, Is.Empty);
        });
    }

    [Test]
    public async Task AnOrganizerWithAnUndeliverableAddress_GetsNothing()
    {
        var organizer = await _f.Db.Context.Organizers.SingleAsync(o => o.Id == _f.OrganizerId);
        organizer.ContactEmail = AnonymizedAccount.EmailFor(_f.OwnerUserId);
        await _f.Db.Context.SaveChangesAsync();

        var outcome = await _service.NotifyDisabledAsync(_f.OrganizerId, MailboxFailureCategories.Timeout);

        Assert.Multiple(() =>
        {
            Assert.That(outcome, Is.EqualTo(MailboxDisabledNotificationOutcome.NoRecipient));
            Assert.That(_queued, Is.Empty);
        });
    }

    [Test]
    public async Task AnOrganizerWhoIsNotThere_GetsNothing()
    {
        var outcome = await _service.NotifyDisabledAsync(Guid.NewGuid(), MailboxFailureCategories.Timeout);

        Assert.That(outcome, Is.EqualTo(MailboxDisabledNotificationOutcome.NoRecipient));
        Assert.That(_queued, Is.Empty);
    }
}
