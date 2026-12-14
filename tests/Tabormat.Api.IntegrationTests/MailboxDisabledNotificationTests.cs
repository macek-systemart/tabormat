using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.MailboxPolling;
using Tabormat.Shared;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// The organizer is told when the platform switches off the download of his mailbox (B-265, D-103), through the real runner, store and notification on
/// PostgreSQL, with a connector whose server always refuses the login: the tenth failure in a row switches the mailbox off and sends one e-mail to the contact
/// address of the organizer, the earlier ones and the rounds after it send nothing, and nothing of the server, the user or of what the server answered is in it.
/// </summary>
public class MailboxDisabledNotificationTests
{
    private const string Host = "imap.victim-orlici.example";
    private const string User = "tabor-secret-user@orlici.example";
    private const string Folder = "SecretFolder";
    private const string ServerSaid = "NO [AUTHENTICATIONFAILED] secret-banner of the server";

    private TabormatApiFactory _factory = null!;
    private SecretProtector _secrets = null!;
    private int _rounds;

    private MailboxPollingRunner Runner => _factory.Services.GetRequiredService<MailboxPollingRunner>();

    [OneTimeSetUp]
    public void SetUp()
    {
        _secrets = new SecretProtector(Options.Create(new MailSecretsSettings { Key = TabormatApiFactory.MailSecretsKey }));
        _factory = new TabormatApiFactory(configureServices: services =>
            services.Replace(ServiceDescriptor.Singleton<IMailboxConnector>(new RefusingConnector(() => Interlocked.Increment(ref _rounds)))));
    }

    [OneTimeTearDown]
    public async Task TearDown()
    {
        await _factory.DisableAllMailboxesAsync();
        _factory.Dispose();
    }

    [SetUp]
    public async Task OnlyTheMailboxOfTheTest()
    {
        // The database is shared: a mailbox another fixture left due would be claimed by the rounds here.
        await _factory.DisableAllMailboxesAsync();
        Interlocked.Exchange(ref _rounds, 0);
    }

    /// <summary>A server that refuses the login, in the words a real one uses; the exception carries what only the server knows.</summary>
    private sealed class RefusingConnector(Action onOpen) : IMailboxConnector
    {
        public Task<IImapSession> OpenImapAsync(MailboxConnection connection, CancellationToken cancellationToken)
        {
            onOpen();
            throw new MailKit.Security.AuthenticationException(ServerSaid);
        }

        public Task<IPop3Session> OpenPop3Async(MailboxConnection connection, CancellationToken cancellationToken)
        {
            onOpen();
            throw new MailKit.Security.AuthenticationException(ServerSaid);
        }
    }

    private async Task<ApiSession> OrganizerWithMailboxAsync(int failuresInARow)
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var now = DateTime.UtcNow;
        await _factory.WithDbAsync(async db =>
        {
            db.OrganizerMailboxes.Add(new OrganizerMailbox
            {
                Id = Guid.NewGuid(),
                OrganizerId = organizer.OrganizerId!.Value,
                Protocol = MailboxProtocol.Imap,
                Host = Host,
                Port = 993,
                Security = OwnSmtpSecurity.SslOnConnect,
                Username = User,
                Folder = Folder,
                PasswordCipher = _secrets.Encrypt("Heslo-ke-schránce-1!"),
                Enabled = true,
                EnabledAt = now,
                VerifiedAt = now,
                BaselineAt = now,
                UidValidity = 7,
                LastUid = 100,
                ConsecutiveFailures = failuresInARow,
                CreatedAt = now,
                UpdatedAt = now,
            });
            await db.SaveChangesAsync();
        });
        return organizer;
    }

    private Task<OrganizerMailbox> StoredAsync(ApiSession organizer) =>
        _factory.WithDbAsync(db => db.OrganizerMailboxes.AsNoTracking().SingleAsync(m => m.OrganizerId == organizer.OrganizerId));

    private static string Everything(EmailMessage message) =>
        string.Join('\n', message.Subject, message.Body, message.To, message.ToName, message.ReplyTo,
            string.Join('\n', message.Headers?.Select(h => $"{h.Key}: {h.Value}") ?? []));

    [Test]
    public async Task TheTenthFailureInARow_SwitchesTheMailboxOff_AndTheOrganizerGetsOneEmailWithTheCategoryOnly()
    {
        var organizer = await OrganizerWithMailboxAsync(failuresInARow: 9);

        Assert.That(await Runner.RunDueAsync(CancellationToken.None), Is.EqualTo(1));

        var stored = await StoredAsync(organizer);
        var message = _factory.EmailQueue.EmailsTo(organizer.Email).Single();
        var category = MailboxFailureText.For(MailboxFailureCategories.AuthenticationFailed);
        Assert.Multiple(() =>
        {
            Assert.That(stored.Enabled, Is.False);
            Assert.That(stored.DisabledReason, Is.EqualTo(MailboxDisabledReasons.TooManyFailures));
            Assert.That(stored.LastErrorCategory, Is.EqualTo(MailboxFailureCategories.AuthenticationFailed));

            Assert.That(message.TemplateCode, Is.EqualTo("mailbox_download_disabled_organizer"));
            Assert.That(message.Headers, Does.ContainKey("Auto-Submitted").WithValue("auto-generated"));
            Assert.That(message.Headers, Does.ContainKey(InboundMailRules.NotificationHeader));
            Assert.That(message.OrganizerId, Is.Null, "a system e-mail through the SMTP server of the instance, not the mailbox of the organizer");
            Assert.That(message.Transport, Is.Null);
            Assert.That(message.Body, Does.Contain(category.Title).And.Contain(category.Advice).And.Contain("/organizer/mail-settings"));

            var everything = Everything(message);
            Assert.That(everything, Does.Not.Contain(Host).And.Not.Contain(User).And.Not.Contain(Folder).And.Not.Contain("secret-banner")
                .And.Not.Contain("AUTHENTICATIONFAILED").And.Not.Contain("Heslo"));
        });
    }

    [Test]
    public async Task AfterTheSwitchOff_NoRoundTakesTheMailbox_AndNothingMoreIsSent()
    {
        var organizer = await OrganizerWithMailboxAsync(failuresInARow: 9);
        await Runner.RunDueAsync(CancellationToken.None);
        var roundsBefore = _rounds;

        var again = await Runner.RunDueAsync(CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(again, Is.Zero, "a mailbox that is off is not due");
            Assert.That(_rounds, Is.EqualTo(roundsBefore));
            Assert.That(_factory.EmailQueue.EmailsTo(organizer.Email).Count(), Is.EqualTo(1), "told once, at the switch-off");
        });
    }

    [Test]
    public async Task AFailureThatIsNotTheTenth_SendsNothing_AndLeavesTheMailboxOn()
    {
        var organizer = await OrganizerWithMailboxAsync(failuresInARow: 8);

        Assert.That(await Runner.RunDueAsync(CancellationToken.None), Is.EqualTo(1));

        var stored = await StoredAsync(organizer);
        Assert.Multiple(() =>
        {
            Assert.That(stored.Enabled, Is.True);
            Assert.That(stored.ConsecutiveFailures, Is.EqualTo(9));
            Assert.That(_factory.EmailQueue.EmailsTo(organizer.Email), Is.Empty);
        });
    }

    [Test]
    public async Task AMailboxTheOrganizerSwitchedOffHimself_IsNotRunAndNothingIsSent()
    {
        var organizer = await OrganizerWithMailboxAsync(failuresInARow: 9);
        await _factory.WithDbAsync(db => db.OrganizerMailboxes
            .Where(m => m.OrganizerId == organizer.OrganizerId)
            .ExecuteUpdateAsync(set => set.SetProperty(m => m.Enabled, false)));

        Assert.That(await Runner.RunDueAsync(CancellationToken.None), Is.Zero);

        Assert.That(_factory.EmailQueue.EmailsTo(organizer.Email), Is.Empty);
    }
}
