using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Shared.DTOs;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

/// <summary>
/// The notification to the organizer that his mailbox has new mail (E3a, D-098): what it says (a count and links, nothing of the message), whom it goes
/// to, when it is not sent (an automatic message, the switch, the interval) and that a notification that was not sent does not use the interval up. The
/// conditional statement that claims the interval is tested against PostgreSQL in the integration tests.
/// </summary>
[TestFixture]
public class InboxNotificationServiceTests
{
    private const string InboxUrl = "https://app.tabormat.test/organizer/inbox";
    private const string SettingsUrl = "https://app.tabormat.test/organizer/mail-settings";

    private InboxFixture _f = null!;
    private InMemoryMailSettingsRepository _settings = null!;
    private List<EmailMessage> _queued = null!;
    private List<Dictionary<string, string>> _rendered = null!;
    private bool _outboxAccepts;
    private bool _templateExists;
    private Exception? _renderFails;
    private InboxNotificationService _service = null!;

    [SetUp]
    public async Task SetUp()
    {
        _f = new InboxFixture();
        await _f.InitializeAsync();
        _settings = new InMemoryMailSettingsRepository();
        _queued = [];
        _rendered = [];
        _outboxAccepts = true;
        _templateExists = true;
        _renderFails = null;

        var renderer = new Mock<IEmailTemplateRenderer>();
        renderer.Setup(r => r.RenderAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string code, Guid campId, Dictionary<string, string> variables, CancellationToken _) =>
            {
                Assert.That(code, Is.EqualTo(InboxNotificationService.TemplateCode));
                Assert.That(campId, Is.EqualTo(Guid.Empty), "an account e-mail has no camp, so no camp template");
                if (_renderFails is not null)
                {
                    throw _renderFails;
                }

                _rendered.Add(variables);
                return _templateExists
                    ? ((RenderedEmailResponse?)new RenderedEmailResponse
                    {
                        Subject = "Tabormat – ve schránce je nová pošta",
                        Body = $"<p>Nepřečtených zpráv: {variables["unreadCount"]}. {variables["inboxUrl"]} {variables["settingsUrl"]}</p>"
                    }, (string?)null, 200)
                    : ((RenderedEmailResponse?)null, "Šablona nenalezena.", 404);
            });
        renderer.Setup(r => r.BuildOrganizerInboxUrl()).Returns(InboxUrl);
        renderer.Setup(r => r.BuildOrganizerMailSettingsUrl()).Returns(SettingsUrl);

        var queue = new Mock<IEmailQueueService>();
        queue.Setup(q => q.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((EmailMessage message, CancellationToken _) =>
            {
                _queued.Add(message);
                return _outboxAccepts;
            });

        _service = new InboxNotificationService(
            new OrganizerRepository(_f.Db.Context),
            _settings,
            new InboxRepository(_f.Db.Context),
            renderer.Object,
            queue.Object,
            _f.Time,
            NullLogger<InboxNotificationService>.Instance);
    }

    [TearDown]
    public void TearDown() => _f.Dispose();

    private Task<InboxNotificationOutcome> NotifyAsync(InboundEmail email) => _service.NotifyNewMailAsync(email);

    // ---------- what it says and whom it goes to ----------

    [Test]
    public async Task NewMail_NotifiesTheContactEmailFromThePlatform_WithACountAndLinks_AndNothingOfTheMessage()
    {
        var email = await _f.AddEmailAsync(e =>
        {
            e.Subject = "Tajný předmět";
            e.TextBody = "Tajný text zprávy";
            e.FromAddress = "tajny.odesilatel@example.test";
            e.FromName = "Tajná Odesílatelka";
        });

        var outcome = await NotifyAsync(email);

        Assert.That(outcome, Is.EqualTo(InboxNotificationOutcome.Sent));
        var message = _queued.Single();
        Assert.Multiple(() =>
        {
            Assert.That(message.To, Is.EqualTo("info@orlici.example"));
            Assert.That(message.TemplateCode, Is.EqualTo(InboxNotificationService.TemplateCode));
            Assert.That((message.OrganizerId, message.NoticeToOrganizerId), Is.EqualTo(((Guid?)null, (Guid?)_f.OrganizerId)), "a system e-mail that says whose it is");
            Assert.That(message.ReplyTo, Is.Null, "the platform's own message: nobody is meant to answer it");
            Assert.That(message.ReplyToName, Is.Null);
            Assert.That(message.Transport, Is.Null, "never through the organizer's own server: the notification must arrive when that one is broken");
            Assert.That(message.Headers, Is.EquivalentTo(new Dictionary<string, string>
            {
                ["Auto-Submitted"] = "auto-generated",
                [InboundMailRules.NotificationHeader] = "inbox-new-mail"
            }));
            Assert.That(message.Attachments, Is.Empty);
            var everything = message.Subject + message.Body + message.To + message.ToName;
            Assert.That(everything, Does.Not.Contain("Tajný").And.Not.Contain("tajny.odesilatel").And.Not.Contain("Odesílatelka"));
            Assert.That(_rendered.Single().Keys, Is.EquivalentTo(new[] { "organizerName", "unreadCount", "inboxUrl", "settingsUrl" }));
            Assert.That(_rendered.Single()["organizerName"], Is.EqualTo("Orlíci Jihlava z. s."));
            Assert.That(_rendered.Single()["unreadCount"], Is.EqualTo("1"));
            Assert.That(_rendered.Single()["inboxUrl"], Is.EqualTo(InboxUrl));
            Assert.That(_rendered.Single()["settingsUrl"], Is.EqualTo(SettingsUrl));
        });
    }

    [Test]
    public async Task TheCount_IsTheUnreadMessagesOfTheMailbox_NotTheReadOrArchivedOnes()
    {
        var current = await _f.AddEmailAsync();
        await _f.AddEmailAsync();
        await _f.AddEmailAsync(e => e.ReadAt = InboxFixture.Now.AddHours(-1));
        await _f.AddEmailAsync(e => e.ArchivedAt = InboxFixture.Now.AddHours(-1));
        var (foreign, _) = await _f.AddForeignOrganizerAsync();
        await _f.AddEmailAsync(organizerId: foreign.Id);

        await NotifyAsync(current);

        Assert.That(_rendered.Single()["unreadCount"], Is.EqualTo("2"));
    }

    [Test]
    public async Task ATemplateThatIsMissing_DoesNotLoseTheNotification()
    {
        _templateExists = false;
        var email = await _f.AddEmailAsync();

        var outcome = await NotifyAsync(email);

        Assert.That(outcome, Is.EqualTo(InboxNotificationOutcome.Sent));
        var message = _queued.Single();
        Assert.Multiple(() =>
        {
            Assert.That(message.Subject, Is.Not.Empty);
            Assert.That(message.Body, Does.Contain("Nepřečtených zpráv: 1").And.Contain(InboxUrl));
        });
    }

    // ---------- when it is not sent ----------

    [Test]
    public async Task AnAutomaticMessage_NeverNotifies_AndDoesNotUseTheInterval()
    {
        var automatic = await _f.AddEmailAsync(e => e.IsAutomatic = true);
        var person = await _f.AddEmailAsync();

        var first = await NotifyAsync(automatic);
        var second = await NotifyAsync(person);

        Assert.Multiple(() =>
        {
            Assert.That(first, Is.EqualTo(InboxNotificationOutcome.Automatic));
            Assert.That(second, Is.EqualTo(InboxNotificationOutcome.Sent), "the automatic message did not take the place of the notification");
            Assert.That(_queued, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task WithTheNotificationsSwitchedOff_NothingIsSent_AndNothingIsClaimed()
    {
        _settings.Stored = new OrganizerMailSettings { Id = Guid.NewGuid(), OrganizerId = _f.OrganizerId, NotifyOnNewMail = false };
        var email = await _f.AddEmailAsync();

        var outcome = await NotifyAsync(email);

        Assert.Multiple(() =>
        {
            Assert.That(outcome, Is.EqualTo(InboxNotificationOutcome.Disabled));
            Assert.That(_queued, Is.Empty);
            Assert.That(_settings.Claims, Is.Zero);
            Assert.That(_settings.Stored!.LastNewMailNotifiedAt, Is.Null);
        });
    }

    [Test]
    public async Task AnOrganizerWithoutAnyStoredSettings_IsNotifiedByDefault_AndTheRowRemembersIt()
    {
        var email = await _f.AddEmailAsync();

        var outcome = await NotifyAsync(email);

        Assert.Multiple(() =>
        {
            Assert.That(outcome, Is.EqualTo(InboxNotificationOutcome.Sent));
            Assert.That(_settings.Stored!.LastNewMailNotifiedAt, Is.EqualTo(InboxFixture.Now));
            Assert.That(_settings.Stored.NotifyOnNewMail, Is.True);
        });
    }

    [Test]
    public async Task OnlyOneNotificationInThirtyMinutes_AndTheFirstMailAfterThemNotifiesAgain()
    {
        var first = await _f.AddEmailAsync();
        var second = await _f.AddEmailAsync();
        var third = await _f.AddEmailAsync();

        var outcomes = new List<InboxNotificationOutcome> { await NotifyAsync(first) };
        _f.Time.Advance(TimeSpan.FromMinutes(29) + TimeSpan.FromSeconds(59));
        outcomes.Add(await NotifyAsync(second));
        _f.Time.Advance(TimeSpan.FromSeconds(1));
        outcomes.Add(await NotifyAsync(third));

        Assert.Multiple(() =>
        {
            Assert.That(outcomes, Is.EqualTo(new[]
            {
                InboxNotificationOutcome.Sent, InboxNotificationOutcome.Throttled, InboxNotificationOutcome.Sent
            }));
            Assert.That(_queued, Has.Count.EqualTo(2));
            Assert.That(_rendered.Select(r => r["unreadCount"]), Is.EqualTo(new[] { "3", "3" }), "what came meanwhile is counted in the next one");
        });
    }

    [Test]
    public async Task WhenTheOutboxDoesNotTakeIt_TheIntervalIsGivenBack_SoTheNextMailTriesAgain()
    {
        _outboxAccepts = false;
        var first = await _f.AddEmailAsync();
        var second = await _f.AddEmailAsync();

        var refused = await NotifyAsync(first);
        _outboxAccepts = true;
        var retried = await NotifyAsync(second);

        Assert.Multiple(() =>
        {
            Assert.That(refused, Is.EqualTo(InboxNotificationOutcome.NotQueued));
            Assert.That(retried, Is.EqualTo(InboxNotificationOutcome.Sent));
        });
    }

    [Test]
    public async Task WhenTheRenderingFails_TheIntervalIsGivenBack_AndTheCallerSeesTheFailure()
    {
        _renderFails = new InvalidOperationException("template broke");
        var email = await _f.AddEmailAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => NotifyAsync(email));

        Assert.That(_settings.Stored!.LastNewMailNotifiedAt, Is.Null);
        _renderFails = null;
        Assert.That(await NotifyAsync(email), Is.EqualTo(InboxNotificationOutcome.Sent));
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("info@orlici.example\r\nBcc: obet@example.test")]
    public async Task AContactEmailThatIsNotAnAddress_GetsNothing_AndNothingIsClaimed(string contactEmail)
    {
        var organizer = await _f.Db.Context.Organizers.SingleAsync(o => o.Id == _f.OrganizerId);
        organizer.ContactEmail = contactEmail;
        await _f.Db.Context.SaveChangesAsync();
        var email = await _f.AddEmailAsync();

        var outcome = await NotifyAsync(email);

        Assert.Multiple(() =>
        {
            Assert.That(outcome, Is.EqualTo(InboxNotificationOutcome.NoRecipient));
            Assert.That(_queued, Is.Empty);
            Assert.That(_settings.Claims, Is.Zero);
        });
    }

    [Test]
    public async Task AnOrganizerWithAnUndeliverableAddress_GetsNothing_AndNoRowOfHisSettingsIsCreated()
    {
        // An address of the reserved domain .invalid (the one of an anonymized account) cannot be delivered: the notification claims nothing, so no row
        // of the settings is created for it, and queues nothing.
        var organizer = await _f.Db.Context.Organizers.SingleAsync(o => o.Id == _f.OrganizerId);
        organizer.ContactEmail = AnonymizedAccount.EmailFor(_f.OwnerUserId);
        await _f.Db.Context.SaveChangesAsync();
        var email = await _f.AddEmailAsync();

        var outcome = await NotifyAsync(email);

        Assert.Multiple(() =>
        {
            Assert.That(outcome, Is.EqualTo(InboxNotificationOutcome.NoRecipient));
            Assert.That(_queued, Is.Empty);
            Assert.That(_settings.Claims, Is.Zero);
            Assert.That(_settings.Stored, Is.Null);
        });
    }

    [Test]
    public async Task AnOrganizerWhoIsNotThere_GetsNothing()
    {
        var email = new InboundEmail { Id = Guid.NewGuid(), OrganizerId = Guid.NewGuid() };

        Assert.That(await NotifyAsync(email), Is.EqualTo(InboxNotificationOutcome.NoRecipient));
        Assert.That(_queued, Is.Empty);
    }
}
