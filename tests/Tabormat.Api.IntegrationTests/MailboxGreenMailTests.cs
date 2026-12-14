using System.Net;
using System.Net.Http.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Pop3;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MimeKit;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.MailboxPolling;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// The download of the organizers' own mailboxes (E5, D-100) against a real IMAP and POP3 server, GreenMail in a container (a pinned image, plain ports; the
/// test host relaxes <c>MailSecurity:AllowPrivateHosts</c>, so STARTTLS is optional and the loopback is allowed). The real connector, tester, runner and store
/// run as in production, only the hosted service that calls the runner every few minutes is replaced by the tests calling it. What is proved here: only the
/// mail that comes after the mailbox is switched on is downloaded, the mailbox stays as it was (nothing read, nothing deleted), no message twice, a wrong
/// password and a missing folder are categories, and a message over the limit is left out. The tests do not compare the bytes of a message: an antivirus
/// that filters mail protocols on the loopback of a developer machine adds a header to what passes through it.
/// </summary>
public class MailboxGreenMailTests
{
    private const string Image = "greenmail/standalone:2.1.15";
    private const string Domain = "orlici.example";
    private const int SmtpPort = 3025;
    private const int Pop3Port = 3110;
    private const int ImapPort = 3143;
    private const int ApiPort = 8080;
    // ASCII: IMAP LOGIN carries a password in the encoding of the server's choice, and GreenMail reads it as Latin-1.
    private const string Password = "Heslo-ke-schrance-1!";

    private IContainer _greenMail = null!;
    private HttpClient _api = null!;
    private string _host = null!;
    private string _root = null!;
    private TabormatApiFactory _factory = null!;
    private SecretProtector _secrets = null!;
    private int _users;

    private MailboxPollingRunner Runner => _factory.Services.GetRequiredService<MailboxPollingRunner>();

    private int Mapped(int port) => _greenMail.GetMappedPublicPort(port);

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _greenMail = new ContainerBuilder(Image)
            .WithEnvironment("GREENMAIL_OPTS", "-Dgreenmail.setup.test.all -Dgreenmail.hostname=0.0.0.0")
            .WithPortBinding(SmtpPort, true)
            .WithPortBinding(Pop3Port, true)
            .WithPortBinding(ImapPort, true)
            .WithPortBinding(ApiPort, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Starting GreenMail API server"))
            .Build();
        await _greenMail.StartAsync();
        _host = IPAddress.Loopback.ToString();
        _api = new HttpClient { BaseAddress = new Uri($"http://{_host}:{Mapped(ApiPort)}") };
        await WaitForTheApiAsync();

        _root = InboundMailTestDelivery.NewRoot();
        _secrets = new SecretProtector(Options.Create(new MailSecretsSettings { Key = TabormatApiFactory.MailSecretsKey }));
        _factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["MailSecurity:AllowPrivateHosts"] = "true",
            ["MailboxPolling:MaxMessageSizeMB"] = "1",
            ["FileStorage:BasePath"] = Path.Combine(_root, "uploads"),
        });
    }

    [OneTimeTearDown]
    public async Task TearDown()
    {
        await _factory.DisableAllMailboxesAsync();
        await _factory.WithDbAsync(db => db.InboundMessages
            .Where(m => m.Status == InboundMessageStatus.Received && (m.Source == InboundMessageSource.Imap || m.Source == InboundMessageSource.Pop3))
            .ExecuteUpdateAsync(set => set.SetProperty(m => m.Status, InboundMessageStatus.Failed).SetProperty(m => m.LastError, "TestLeftover")));
        _factory.Dispose();
        _api.Dispose();
        await _greenMail.DisposeAsync();
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    // Every test sees only its own mailbox due: the database is shared with the other fixtures.
    [SetUp]
    public Task OnlyMine() => _factory.DisableAllMailboxesAsync();

    // ---------- helpers ----------

    // The log line the container waits for comes before the REST API takes requests, and the port forwarding of Docker accepts a connection it then
    // drops ("the response ended prematurely") on a loaded machine; a user is created only once the API answers.
    private async Task WaitForTheApiAsync()
    {
        var deadline = DateTime.UtcNow.AddSeconds(60);
        for (;;)
        {
            try
            {
                using var response = await _api.GetAsync("/api/configuration");
                if (response.IsSuccessStatusCode)
                {
                    return;
                }
            }
            catch (HttpRequestException) when (DateTime.UtcNow < deadline)
            {
                // Not up yet.
            }

            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException("The REST API of GreenMail did not answer in 60 s.");
            }

            await Task.Delay(250);
        }
    }

    /// <summary>A user of the server (the login is the user name of the mailbox, the address is <c>login@orlici.example</c>).</summary>
    private async Task<string> NewUserAsync()
    {
        var login = $"user{Interlocked.Increment(ref _users)}-{Guid.NewGuid():N}"[..20];
        var response = await _api.PostAsJsonAsync("/api/user", new { login, email = $"{login}@{Domain}", password = Password });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return login;
    }

    /// <summary>Mail to the user of the server, over its SMTP port.</summary>
    private async Task DeliverAsync(string login, string subject, int bodyBytes = 200)
    {
        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse($"Jana Nováková <jana-{Guid.NewGuid():N}@sender.example.test>"));
        message.To.Add(MailboxAddress.Parse($"{login}@{Domain}"));
        message.Subject = subject;
        message.Body = new TextPart("plain") { Text = Body(bodyBytes) };
        using var smtp = new SmtpClient();
        await smtp.ConnectAsync(_host, Mapped(SmtpPort), SecureSocketOptions.None);
        await smtp.SendAsync(message);
        await smtp.DisconnectAsync(true);
    }

    private static string Body(int bytes)
    {
        var line = new string('x', 70);
        var lines = Math.Max(1, bytes / (line.Length + 2));
        return string.Join("\r\n", Enumerable.Repeat(line, lines));
    }

    private static string Url(ApiSession organizer, string suffix = "") => $"/api/organizers/{organizer.OrganizerId}/mail-settings/mailbox{suffix}";

    private UpdateMailboxRequest Request(MailboxProtocol protocol, string login, string password = Password, string? folder = null, bool enabled = true, int? port = null) => new()
    {
        Protocol = protocol,
        Host = _host,
        Port = port ?? Mapped(protocol == MailboxProtocol.Imap ? ImapPort : Pop3Port),
        Security = OwnSmtpSecurity.StartTls,
        Username = login,
        Password = password,
        Folder = folder,
        Enabled = enabled
    };

    private static async Task<MailboxTestResponse> TestAsync(ApiSession organizer)
    {
        var response = await organizer.Client.PostAsync(Url(organizer, "/test"), null);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<MailboxTestResponse>())!;
    }

    /// <summary>A new organizer with the mailbox saved, switched on and tested: the starting point is what is in the mailbox now.</summary>
    private async Task<ApiSession> ActiveAsync(MailboxProtocol protocol, string login, string? folder = null)
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var put = await organizer.Client.PutAsJsonAsync(Url(organizer), Request(protocol, login, folder: folder));
        Assert.That(put.StatusCode, Is.EqualTo(HttpStatusCode.OK), await put.Content.ReadAsStringAsync());
        var test = await TestAsync(organizer);
        Assert.That(test.Success, Is.True, test.Category);
        return organizer;
    }

    /// <summary>One round of the download of this organizer's mailbox, started as the button "Stáhnout hned" does.</summary>
    private async Task RoundAsync(ApiSession organizer)
    {
        var poll = await organizer.Client.PostAsync(Url(organizer, "/poll-now"), null);
        Assert.That(poll.StatusCode, Is.EqualTo(HttpStatusCode.OK), await poll.Content.ReadAsStringAsync());
        Assert.That(await Runner.RunDueAsync(CancellationToken.None), Is.EqualTo(1), "the mailbox was due and is the only one");
    }

    private Task<OrganizerMailbox> MailboxAsync(ApiSession organizer) =>
        _factory.WithDbAsync(db => db.OrganizerMailboxes.AsNoTracking().SingleAsync(m => m.OrganizerId == organizer.OrganizerId));

    /// <summary>The subjects of what the organizer's download stored, oldest first.</summary>
    private async Task<List<string>> StoredSubjectsAsync(ApiSession organizer)
    {
        var rows = await _factory.WithDbAsync(db => db.InboundMessages.AsNoTracking()
            .Where(m => m.OrganizerId == organizer.OrganizerId).OrderBy(m => m.ReceivedAt).ThenBy(m => m.Id).ToListAsync());
        var subjects = new List<string>();
        foreach (var row in rows)
        {
            await using var stream = File.OpenRead(Path.Combine(_root, "uploads", row.RawPath));
            subjects.Add((await MimeMessage.LoadAsync(stream)).Subject ?? string.Empty);
        }

        // The order of two messages stored in the same millisecond is not the order they came in; the tests compare sets where it would matter.
        return subjects;
    }

    private async Task<List<InboundMessage>> StoredAsync(ApiSession organizer) =>
        await _factory.WithDbAsync(db => db.InboundMessages.AsNoTracking().Where(m => m.OrganizerId == organizer.OrganizerId).ToListAsync());

    // ---------- IMAP ----------

    [Test]
    public async Task Imap_DownloadsOnlyTheMailThatCameAfterTheMailboxWasSwitchedOn_NewMailOnce()
    {
        var login = await NewUserAsync();
        await DeliverAsync(login, "stará 1");
        await DeliverAsync(login, "stará 2");
        var organizer = await ActiveAsync(MailboxProtocol.Imap, login);
        var started = await MailboxAsync(organizer);
        Assert.Multiple(() =>
        {
            Assert.That(started.BaselineAt, Is.Not.Null);
            Assert.That(started.UidValidity, Is.Not.Null);
            Assert.That(started.LastUid, Is.EqualTo(2), "the starting point is the last message that is there");
        });

        await DeliverAsync(login, "nová 1");
        await DeliverAsync(login, "nová 2");
        await DeliverAsync(login, "nová 3");
        await RoundAsync(organizer);

        var mailbox = await MailboxAsync(organizer);
        var stored = await StoredAsync(organizer);
        await Assert.MultipleAsync(async () =>
        {
            Assert.That(await StoredSubjectsAsync(organizer), Is.EquivalentTo(new[] { "nová 1", "nová 2", "nová 3" }));
            Assert.That(stored.Select(m => m.Source), Is.All.EqualTo(InboundMessageSource.Imap));
            Assert.That(stored.Select(m => m.Status), Is.All.EqualTo(InboundMessageStatus.Received));
            Assert.That(mailbox.LastUid, Is.EqualTo(5));
            Assert.That(mailbox.ConsecutiveFailures, Is.Zero);
            Assert.That(mailbox.LastErrorCategory, Is.Null);
            Assert.That(mailbox.LastSuccessAt, Is.Not.Null);
            Assert.That(mailbox.NextPollAt, Is.GreaterThan(DateTime.UtcNow));
            Assert.That(mailbox.LeaseUntil, Is.Null);
        });

        await RoundAsync(organizer);
        Assert.That((await StoredAsync(organizer)).Count, Is.EqualTo(3), "nothing new, nothing stored again");

        await DeliverAsync(login, "nová 4");
        await RoundAsync(organizer);
        Assert.That(await StoredSubjectsAsync(organizer), Is.EquivalentTo(new[] { "nová 1", "nová 2", "nová 3", "nová 4" }));
    }

    [Test]
    public async Task Imap_LeavesTheMailboxAsItWas_NothingIsReadMarkedOrDeleted()
    {
        var login = await NewUserAsync();
        var organizer = await ActiveAsync(MailboxProtocol.Imap, login);
        await DeliverAsync(login, "přečteme");
        await DeliverAsync(login, "ale nesmažeme");

        await RoundAsync(organizer);

        Assert.That((await StoredAsync(organizer)).Count, Is.EqualTo(2));
        using var imap = new ImapClient();
        await imap.ConnectAsync(_host, Mapped(ImapPort), SecureSocketOptions.None);
        await imap.AuthenticateAsync(login, Password);
        var inbox = imap.Inbox;
        await inbox.OpenAsync(FolderAccess.ReadOnly);
        var summaries = await inbox.FetchAsync(0, -1, MessageSummaryItems.Flags | MessageSummaryItems.UniqueId);
        Assert.Multiple(() =>
        {
            Assert.That(summaries, Has.Count.EqualTo(2), "nothing was deleted");
            Assert.That(summaries.Select(s => s.Flags!.Value & (MessageFlags.Seen | MessageFlags.Deleted | MessageFlags.Answered | MessageFlags.Flagged)),
                Is.All.EqualTo(MessageFlags.None), "nothing was marked, the download read the mail without opening it");
        });
        await imap.DisconnectAsync(true);
    }

    [Test]
    public async Task Imap_ADifferentFolder_IsTheOneThatIsDownloaded()
    {
        var login = await NewUserAsync();
        using (var imap = new ImapClient())
        {
            await imap.ConnectAsync(_host, Mapped(ImapPort), SecureSocketOptions.None);
            await imap.AuthenticateAsync(login, Password);
            await imap.GetFolder(imap.PersonalNamespaces[0]).CreateAsync("Tabor", true);
            await imap.DisconnectAsync(true);
        }
        var organizer = await ActiveAsync(MailboxProtocol.Imap, login, folder: "Tabor");

        using (var imap = new ImapClient())
        {
            await imap.ConnectAsync(_host, Mapped(ImapPort), SecureSocketOptions.None);
            await imap.AuthenticateAsync(login, Password);
            var folder = await imap.GetFolderAsync("Tabor");
            await folder.OpenAsync(FolderAccess.ReadWrite);
            var message = new MimeMessage();
            message.From.Add(MailboxAddress.Parse("jana@sender.example.test"));
            message.To.Add(MailboxAddress.Parse($"{login}@{Domain}"));
            message.Subject = "do složky";
            message.Body = new TextPart("plain") { Text = "Dobrý den." };
            await folder.AppendAsync(message);
            await imap.DisconnectAsync(true);
        }
        await DeliverAsync(login, "do doručené");
        await RoundAsync(organizer);

        Assert.That(await StoredSubjectsAsync(organizer), Is.EqualTo(new[] { "do složky" }), "what is in the inbox is not this mailbox's mail");
    }

    [Test]
    public async Task Imap_AMessageOverTheLimit_IsLeftOut_TheCursorMovesPastIt_AndItIsNotTriedAgain()
    {
        var login = await NewUserAsync();
        var organizer = await ActiveAsync(MailboxProtocol.Imap, login);

        await DeliverAsync(login, "malá před");
        await DeliverAsync(login, "velká", bodyBytes: 1_600_000);
        await DeliverAsync(login, "malá po");
        await RoundAsync(organizer);
        var first = await MailboxAsync(organizer);
        await RoundAsync(organizer);

        var second = await MailboxAsync(organizer);
        var stored = await StoredAsync(organizer);
        await Assert.MultipleAsync(async () =>
        {
            Assert.That(await StoredSubjectsAsync(organizer), Is.EquivalentTo(new[] { "malá před", "malá po" }));
            Assert.That(stored.Max(m => m.Size), Is.LessThan(1024 * 1024), "nothing over the limit reached the disk or the queue");
            Assert.That(first.SkippedTooLargeCount, Is.EqualTo(1));
            Assert.That(first.LastUid, Is.EqualTo(3), "past the big one");
            Assert.That(first.ConsecutiveFailures, Is.Zero, "a message that is too big is not a failure of the server");
            Assert.That(second.SkippedTooLargeCount, Is.EqualTo(1), "it was not tried again");
            Assert.That(second.LastUid, Is.EqualTo(3));
        });
    }

    [Test]
    public async Task Imap_AWrongPassword_IsACategory_AtTheTest_AndAtARound_AndNeitherTheTextNorThePasswordIsKept()
    {
        var login = await NewUserAsync();
        var organizer = await _factory.RegisterOrganizerAsync();
        var put = await organizer.Client.PutAsJsonAsync(Url(organizer), Request(MailboxProtocol.Imap, login, password: "spatne-heslo"));
        Assert.That(put.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var response = await organizer.Client.PostAsync(Url(organizer, "/test"), null);
        var body = await response.Content.ReadAsStringAsync();

        var afterTest = await MailboxAsync(organizer);
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(body, Does.Contain(MailboxFailureCategories.AuthenticationFailed).And.Not.Contain("spatne-heslo").And.Not.Contain(login));
            Assert.That(afterTest.VerifiedAt, Is.Null, "nothing is downloaded with a password that was not accepted");
            Assert.That(afterTest.LastErrorCategory, Is.EqualTo(MailboxFailureCategories.AuthenticationFailed));
        });

        // A password that was good once and is not any more: the round of a verified mailbox fails with the category and counts.
        var other = await ActiveAsync(MailboxProtocol.Imap, login);
        await _factory.WithDbAsync(db => db.OrganizerMailboxes.Where(m => m.OrganizerId == other.OrganizerId)
            .ExecuteUpdateAsync(set => set.SetProperty(m => m.PasswordCipher, _secrets.Encrypt("zmenene-heslo"))));
        await DeliverAsync(login, "nedoručí se");
        await RoundAsync(other);

        var failed = await MailboxAsync(other);
        Assert.Multiple(() =>
        {
            Assert.That(failed.LastErrorCategory, Is.EqualTo(MailboxFailureCategories.AuthenticationFailed));
            Assert.That(failed.ConsecutiveFailures, Is.EqualTo(1));
            Assert.That(failed.Enabled, Is.True, "one failure does not switch it off");
            Assert.That(failed.NextPollAt, Is.GreaterThan(DateTime.UtcNow));
        });
        Assert.That(await StoredAsync(other), Is.Empty);
    }

    [Test]
    public async Task Imap_AFolderThatDoesNotExist_IsACategory()
    {
        var login = await NewUserAsync();
        var organizer = await _factory.RegisterOrganizerAsync();
        await organizer.Client.PutAsJsonAsync(Url(organizer), Request(MailboxProtocol.Imap, login, folder: "Neexistuje"));

        var result = await TestAsync(organizer);

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.False);
            Assert.That(result.Category, Is.EqualTo(MailboxFailureCategories.FolderNotFound));
        });
    }

    [Test]
    public async Task AServerThatIsNotThere_IsACategory_AndTheOrganizerCanStillSaveTheMailbox()
    {
        var login = await NewUserAsync();
        var organizer = await _factory.RegisterOrganizerAsync();
        var put = await organizer.Client.PutAsJsonAsync(Url(organizer), Request(MailboxProtocol.Imap, login, port: 1));
        Assert.That(put.StatusCode, Is.EqualTo(HttpStatusCode.OK), "the port is allowed in the test host, nobody listens on it");

        var result = await TestAsync(organizer);

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.False);
            Assert.That(result.Category, Is.EqualTo(MailboxFailureCategories.ConnectionFailed));
        });
    }

    // ---------- POP3 ----------

    [Test]
    public async Task Pop3_DownloadsOnlyTheMailThatCameAfterTheMailboxWasSwitchedOn_AndDeletesNothing()
    {
        var login = await NewUserAsync();
        await DeliverAsync(login, "stará");
        var organizer = await ActiveAsync(MailboxProtocol.Pop3, login);
        var mailbox = await MailboxAsync(organizer);
        var seenAtStart = await _factory.WithDbAsync(db => db.OrganizerMailboxSeenUids.CountAsync(u => u.MailboxId == mailbox.Id));
        Assert.That(seenAtStart, Is.EqualTo(1), "the message that is there is the starting point");

        await DeliverAsync(login, "nová 1");
        await DeliverAsync(login, "nová 2");
        await RoundAsync(organizer);
        await RoundAsync(organizer);

        var stored = await StoredAsync(organizer);
        await Assert.MultipleAsync(async () =>
        {
            Assert.That(await StoredSubjectsAsync(organizer), Is.EquivalentTo(new[] { "nová 1", "nová 2" }), "once each, over two rounds");
            Assert.That(stored.Select(m => m.Source), Is.All.EqualTo(InboundMessageSource.Pop3));
            Assert.That(await _factory.WithDbAsync(db => db.OrganizerMailboxSeenUids.CountAsync(u => u.MailboxId == mailbox.Id)), Is.EqualTo(3));
            Assert.That((await MailboxAsync(organizer)).ConsecutiveFailures, Is.Zero);
        });

        using var pop3 = new Pop3Client();
        await pop3.ConnectAsync(_host, Mapped(Pop3Port), SecureSocketOptions.None);
        await pop3.AuthenticateAsync(login, Password);
        Assert.That(pop3.Count, Is.EqualTo(3), "the download never deletes");
        await pop3.DisconnectAsync(true);
    }

    [Test]
    public async Task Pop3_AMessageThatTheServerNoLongerHas_IsForgotten_AndAnOverTheLimitOneIsLeftOut()
    {
        var login = await NewUserAsync();
        var organizer = await ActiveAsync(MailboxProtocol.Pop3, login);
        var mailbox = await MailboxAsync(organizer);

        await DeliverAsync(login, "malá");
        await DeliverAsync(login, "velká", bodyBytes: 1_600_000);
        await RoundAsync(organizer);
        await RoundAsync(organizer);

        var afterBig = await MailboxAsync(organizer);
        var uidls = await _factory.WithDbAsync(db => db.OrganizerMailboxSeenUids.Where(u => u.MailboxId == mailbox.Id).Select(u => u.Uidl).ToListAsync());
        await Assert.MultipleAsync(async () =>
        {
            Assert.That(await StoredSubjectsAsync(organizer), Is.EqualTo(new[] { "malá" }));
            Assert.That(afterBig.SkippedTooLargeCount, Is.EqualTo(1), "left out once, not at every round");
            Assert.That(uidls, Has.Count.EqualTo(2), "the big one is marked as seen, so it is not tried again");
        });

        // The organizer (or another client) deletes the big one from the server: its UIDL is not forgotten at once (a listing that lacks it for a moment
        // would make every message new), but once the server has not listed it for Pop3ForgetAfter, so the list does not grow for ever.
        using (var pop3 = new Pop3Client())
        {
            await pop3.ConnectAsync(_host, Mapped(Pop3Port), SecureSocketOptions.None);
            await pop3.AuthenticateAsync(login, Password);
            await pop3.DeleteMessageAsync(1);
            await pop3.DisconnectAsync(true);
        }
        await RoundAsync(organizer);

        var afterDelete = await _factory.WithDbAsync(db => db.OrganizerMailboxSeenUids.Where(u => u.MailboxId == mailbox.Id).ToListAsync());
        Assert.Multiple(() =>
        {
            Assert.That(afterDelete, Has.Count.EqualTo(2), "not forgotten at the first listing that lacks it");
            Assert.That(afterDelete.Count(u => u.MissingSince is not null), Is.EqualTo(1), "but the clock of the one the server lacks has started");
        });

        await _factory.WithDbAsync(db => db.OrganizerMailboxSeenUids
            .Where(u => u.MailboxId == mailbox.Id && u.MissingSince != null)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.MissingSince, (DateTime?)DateTime.UtcNow.AddDays(-8))));
        await RoundAsync(organizer);

        var remaining = await _factory.WithDbAsync(db => db.OrganizerMailboxSeenUids.Where(u => u.MailboxId == mailbox.Id).Select(u => u.Uidl).ToListAsync());
        Assert.That(remaining, Has.Count.EqualTo(1), "only what the server still has, once it has lacked the other for the whole forget time");
    }

    [Test]
    public async Task Pop3_AWrongPassword_IsACategory()
    {
        var login = await NewUserAsync();
        var organizer = await _factory.RegisterOrganizerAsync();
        await organizer.Client.PutAsJsonAsync(Url(organizer), Request(MailboxProtocol.Pop3, login, password: "spatne-heslo"));

        var result = await TestAsync(organizer);

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.False);
            Assert.That(result.Category, Is.EqualTo(MailboxFailureCategories.AuthenticationFailed));
        });
    }
}
