using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// The organizer's own mailbox (E5, D-100) through the real API on PostgreSQL: what is stored and what is never returned, who may do what (the admin
/// nothing, not even read), the rules of saving (the password again when the server changes, the server must be allowed), the test of the connection
/// (a stub stands in for the server) and what it records, what changing, switching off and deleting a mailbox does to its starting point, and the budget
/// of the test.
/// </summary>
public class OrganizerMailboxTests
{
    private const string Password = "Heslo-ke-schránce-1!";
    private const string FailingHost = "fail.orlici.example";

    private TabormatApiFactory _factory = null!;
    private TabormatApiFactory _noKey = null!;
    private TabormatApiFactory _limited = null!;
    private StubTester _tester = null!;
    private SecretProtector _secrets = null!;

    /// <summary>What happens right after the service has read the mailbox of a save, before it writes (a round of the poller claiming the mailbox); null = nothing.</summary>
    private Func<Task>? _afterRead;

    [OneTimeSetUp]
    public void SetUp()
    {
        _tester = new StubTester();
        _secrets = new SecretProtector(Options.Create(new MailSecretsSettings { Key = TabormatApiFactory.MailSecretsKey }));
        _factory = new TabormatApiFactory(configureServices: Stubs);
        _noKey = new TabormatApiFactory(new Dictionary<string, string?> { ["MailSecrets:Key"] = "" }, Stubs);
        _limited = new TabormatApiFactory(new Dictionary<string, string?> { ["RateLimiting:MailboxTestPermitLimit"] = "2" }, Stubs);
    }

    [OneTimeTearDown]
    public async Task TearDown()
    {
        // The database is shared: no mailbox of these tests may stay due for the rounds of another fixture.
        await _factory.DisableAllMailboxesAsync();
        _factory.Dispose();
        _noKey.Dispose();
        _limited.Dispose();
    }

    private void Stubs(IServiceCollection services)
    {
        services.Replace(ServiceDescriptor.Singleton<IMailboxTester>(_tester));
        services.Replace(ServiceDescriptor.Singleton<IMailHostResolver>(new PublicResolver()));
        services.Replace(ServiceDescriptor.Scoped<IOrganizerMailboxRepository>(
            sp => new RacingRepository(ActivatorUtilities.CreateInstance<OrganizerMailboxRepository>(sp), () => _afterRead)));
    }

    /// <summary>The real repository that lets something happen between the read of the mailbox and the write of the save, which is where a round of the poller can come in.</summary>
    private sealed class RacingRepository(IOrganizerMailboxRepository inner, Func<Func<Task>?> afterRead) : IOrganizerMailboxRepository
    {
        public async Task<OrganizerMailbox?> GetByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default)
        {
            var mailbox = await inner.GetByOrganizerIdAsync(organizerId, cancellationToken);
            if (afterRead() is { } race)
            {
                await race();
            }

            return mailbox;
        }

        public Task<OrganizerMailbox?> GetReadOnlyByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default) =>
            inner.GetReadOnlyByOrganizerIdAsync(organizerId, cancellationToken);

        public Task AddAsync(OrganizerMailbox mailbox, CancellationToken cancellationToken = default) => inner.AddAsync(mailbox, cancellationToken);

        public Task<bool> DeleteByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default) =>
            inner.DeleteByOrganizerIdAsync(organizerId, cancellationToken);

        public Task SaveChangesClearingSeenUidsAsync(Guid mailboxId, CancellationToken cancellationToken = default) =>
            inner.SaveChangesClearingSeenUidsAsync(mailboxId, cancellationToken);

        public Task SaveChangesAsync(CancellationToken cancellationToken = default) => inner.SaveChangesAsync(cancellationToken);

        public Task<bool> MarkVerifiedAsync(
            Guid organizerId, MailboxTestedDetails tested, DateTime verifiedAt, MailboxBaseline? baseline, CancellationToken cancellationToken = default) =>
            inner.MarkVerifiedAsync(organizerId, tested, verifiedAt, baseline, cancellationToken);

        public Task<bool> RecordTestFailureAsync(
            Guid organizerId, MailboxTestedDetails tested, string category, CancellationToken cancellationToken = default) =>
            inner.RecordTestFailureAsync(organizerId, tested, category, cancellationToken);

        public Task<bool> RequestPollAsync(Guid organizerId, DateTime now, CancellationToken cancellationToken = default) =>
            inner.RequestPollAsync(organizerId, now, cancellationToken);
    }

    /// <summary>The test of the connection without a connection: a host that fails, and the connections it was asked for. It records a starting point when asked for one.</summary>
    private sealed class StubTester : IMailboxTester
    {
        public ConcurrentQueue<MailboxConnection> Requests { get; } = new();

        public IReadOnlyList<string> Uidls { get; set; } = ["u1", "u2"];

        public Task<MailboxTestResult> TestAsync(MailboxConnection connection, bool includeBaseline, CancellationToken cancellationToken = default)
        {
            Requests.Enqueue(connection);
            if (connection.Host == FailingHost)
            {
                return Task.FromResult(MailboxTestResult.Failed(MailboxFailureCategories.AuthenticationFailed));
            }

            var baseline = includeBaseline
                ? connection.Protocol == MailboxProtocol.Imap ? new MailboxBaseline(77, 12, []) : new MailboxBaseline(null, null, Uidls)
                : null;
            return Task.FromResult(MailboxTestResult.Passed(12, baseline));
        }
    }

    private sealed class PublicResolver : IMailHostResolver
    {
        public Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<IPAddress>>([host.StartsWith("internal.", StringComparison.Ordinal) ? IPAddress.Parse("10.0.0.5") : IPAddress.Parse("93.184.216.34")]);
    }

    private static UpdateMailboxRequest Imap(
        string host = "imap.orlici.example", string? password = Password, bool enabled = false, int port = 993, string username = "tabor@orlici.example",
        string? folder = null) => new()
    {
        Protocol = MailboxProtocol.Imap,
        Host = host,
        Port = port,
        Security = OwnSmtpSecurity.SslOnConnect,
        Username = username,
        Password = password,
        Folder = folder,
        Enabled = enabled
    };

    private static UpdateMailboxRequest Pop3(string? password = Password, bool enabled = false) => new()
    {
        Protocol = MailboxProtocol.Pop3,
        Host = "pop.orlici.example",
        Port = 995,
        Security = OwnSmtpSecurity.SslOnConnect,
        Username = "tabor@orlici.example",
        Password = password,
        Enabled = enabled
    };

    private static string Url(ApiSession organizer, string suffix = "") => $"/api/organizers/{organizer.OrganizerId}/mail-settings/mailbox{suffix}";

    private static Task<HttpResponseMessage> PutAsync(ApiSession organizer, UpdateMailboxRequest request) => organizer.Client.PutAsJsonAsync(Url(organizer), request);

    private static Task<HttpResponseMessage> TestAsync(ApiSession organizer) => organizer.Client.PostAsync(Url(organizer, "/test"), null);

    private static Task<HttpResponseMessage> PollNowAsync(ApiSession organizer) => organizer.Client.PostAsync(Url(organizer, "/poll-now"), null);

    private static async Task<MailboxResponse> BodyAsync(HttpResponseMessage response)
    {
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<MailboxResponse>())!;
    }

    private static async Task<MailboxResponse> SaveAsync(ApiSession organizer, UpdateMailboxRequest request) => await BodyAsync(await PutAsync(organizer, request));

    private static async Task<MailboxTestResponse> RunTestAsync(ApiSession organizer)
    {
        var response = await TestAsync(organizer);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<MailboxTestResponse>())!;
    }

    private Task<OrganizerMailbox> StoredAsync(ApiSession organizer) =>
        _factory.WithDbAsync(db => db.OrganizerMailboxes.AsNoTracking().SingleAsync(m => m.OrganizerId == organizer.OrganizerId));

    private Task<List<string>> UidlsAsync(ApiSession organizer) =>
        _factory.WithDbAsync(db => db.OrganizerMailboxSeenUids.AsNoTracking()
            .Where(u => u.Mailbox.OrganizerId == organizer.OrganizerId).Select(u => u.Uidl).OrderBy(u => u).ToListAsync());

    private Task SetAsync(ApiSession organizer, Action<OrganizerMailbox> change) =>
        _factory.WithDbAsync(async db =>
        {
            var mailbox = await db.OrganizerMailboxes.SingleAsync(m => m.OrganizerId == organizer.OrganizerId);
            change(mailbox);
            await db.SaveChangesAsync();
        });

    /// <summary>The mailbox saved, switched on and tested: it has its starting point and is due.</summary>
    private async Task<ApiSession> ActiveImapAsync()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await SaveAsync(organizer, Imap(enabled: true));
        Assert.That((await RunTestAsync(organizer)).Success, Is.True);
        return organizer;
    }

    // ==================== the mailbox ====================

    [Test]
    public async Task AnOrganizerThatNeverSavedAnything_GetsAnEmptyMailbox_AndTheReadCreatesNothing()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var mailbox = await BodyAsync(await organizer.Client.GetAsync(Url(organizer)));

        Assert.Multiple(() =>
        {
            Assert.That(mailbox.Available, Is.True);
            Assert.That(mailbox.Exists, Is.False);
            Assert.That(mailbox.Active, Is.False);
            Assert.That(mailbox.HasPassword, Is.False);
            Assert.That(mailbox.MaxMessageSizeMb, Is.GreaterThan(0));
        });
        Assert.That(await _factory.WithDbAsync(db => db.OrganizerMailboxes.AnyAsync(m => m.OrganizerId == organizer.OrganizerId)), Is.False);
    }

    [Test]
    public async Task ThePassword_IsStoredEncrypted_AndNeverReturnedInAnyAnswer()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var put = await PutAsync(organizer, Imap(enabled: true));
        var putBody = await put.Content.ReadAsStringAsync();
        var getBody = await (await organizer.Client.GetAsync(Url(organizer))).Content.ReadAsStringAsync();
        var testBody = await (await TestAsync(organizer)).Content.ReadAsStringAsync();
        var pollBody = await (await PollNowAsync(organizer)).Content.ReadAsStringAsync();

        Assert.That(put.StatusCode, Is.EqualTo(HttpStatusCode.OK), putBody);
        foreach (var body in new[] { putBody, getBody, testBody, pollBody })
        {
            Assert.That(body, Does.Not.Contain(Password).And.Not.Contain("v1.").And.Not.Contain("PasswordCipher"));
        }

        Assert.That(JsonDocument.Parse(getBody).RootElement.GetProperty("hasPassword").GetBoolean(), Is.True);
        var stored = await StoredAsync(organizer);
        Assert.That(stored.PasswordCipher, Does.StartWith("v1.").And.Not.Contain(Password));
        Assert.That(_secrets.Decrypt(stored.PasswordCipher!), Is.EqualTo(Password));
    }

    [Test]
    public async Task TheAdmin_CanNeitherReadNorWriteNorTestNorDeleteNorPoll()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await SaveAsync(organizer, Imap());
        var admin = await _factory.LoginAdminAsync();

        var responses = new[]
        {
            await admin.Client.GetAsync(Url(organizer)),
            await admin.Client.PutAsJsonAsync(Url(organizer), Imap(host: "imap.evil.example")),
            await admin.Client.DeleteAsync(Url(organizer)),
            await admin.Client.PostAsync(Url(organizer, "/test"), null),
            await admin.Client.PostAsync(Url(organizer, "/poll-now"), null),
        };

        foreach (var response in responses)
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(await response.ErrorAsync(), Is.EqualTo(ResourceAccess.AdminCannotAct));
        }
        Assert.That((await StoredAsync(organizer)).Host, Is.EqualTo("imap.orlici.example"));
        Assert.That(_tester.Requests.Any(r => r.Host == "imap.evil.example"), Is.False);
    }

    // ==================== what the organizer sees of the download (B-296, D-103) ====================

    private static async Task<(OrganizerMailStatusResponse Status, string Json)> MailStatusOfAsync(ApiSession organizer)
    {
        var response = await organizer.Client.GetAsync($"/api/organizers/{organizer.OrganizerId}/mail-status");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var json = await response.Content.ReadAsStringAsync();
        return (JsonSerializer.Deserialize<OrganizerMailStatusResponse>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!, json);
    }

    [Test]
    public async Task TheOrganizer_SeesEveryStateOfTheDownload_AndNeverWhereTheMailLivesNorWhatTheServerSaid()
    {
        var none = await _factory.RegisterOrganizerAsync();
        var off = await _factory.RegisterOrganizerAsync();
        await SaveAsync(off, Pop3());
        var unverified = await _factory.RegisterOrganizerAsync();
        await SaveAsync(unverified, Imap(enabled: true));
        var running = await ActiveImapAsync();
        var success = new DateTime(2026, 12, 1, 8, 30, 0, DateTimeKind.Utc);
        await SetAsync(running, m => m.LastSuccessAt = success);
        var failing = await ActiveImapAsync();
        await SetAsync(failing, m =>
        {
            m.LastErrorCategory = MailboxFailureCategories.AuthenticationFailed;
            m.ConsecutiveFailures = 3;
        });
        var disabled = await ActiveImapAsync();
        await SetAsync(disabled, m =>
        {
            m.Enabled = false;
            m.DisabledReason = MailboxDisabledReasons.TooManyFailures;
            m.LastErrorCategory = MailboxFailureCategories.ConnectionFailed;
            m.ConsecutiveFailures = 10;
        });

        var results = new Dictionary<string, (OrganizerMailStatusResponse Status, string Json)>
        {
            ["none"] = await MailStatusOfAsync(none),
            ["off"] = await MailStatusOfAsync(off),
            ["unverified"] = await MailStatusOfAsync(unverified),
            ["running"] = await MailStatusOfAsync(running),
            ["failing"] = await MailStatusOfAsync(failing),
            ["disabled"] = await MailStatusOfAsync(disabled),
        };

        Assert.Multiple(() =>
        {
            Assert.That(results["none"].Status.MailboxState, Is.EqualTo(MailboxDownloadState.NotSet));
            Assert.That(results["none"].Status.MailboxProtocol, Is.Null);
            Assert.That(results["off"].Status.MailboxState, Is.EqualTo(MailboxDownloadState.Off));
            Assert.That(results["off"].Status.MailboxProtocol, Is.EqualTo(MailboxProtocol.Pop3));
            Assert.That(results["unverified"].Status.MailboxState, Is.EqualTo(MailboxDownloadState.NotVerified));
            Assert.That(results["running"].Status.MailboxState, Is.EqualTo(MailboxDownloadState.Running));
            Assert.That(results["running"].Status.MailboxProtocol, Is.EqualTo(MailboxProtocol.Imap));
            Assert.That(results["running"].Status.MailboxLastSuccessAt, Is.EqualTo(success));
            Assert.That(results["running"].Status.MailboxLastFailureCategory, Is.Null);
            Assert.That(results["failing"].Status.MailboxState, Is.EqualTo(MailboxDownloadState.Failing));
            Assert.That(results["failing"].Status.MailboxLastFailureCategory, Is.EqualTo(MailboxFailureCategories.AuthenticationFailed));
            Assert.That(results["disabled"].Status.MailboxState, Is.EqualTo(MailboxDownloadState.DisabledByPlatform));
            Assert.That(results["disabled"].Status.MailboxLastFailureCategory, Is.EqualTo(MailboxFailureCategories.ConnectionFailed));

            // Nothing of where the organizer's mail lives or of the account, in no state: the response has no such field and no value of it anywhere.
            foreach (var (state, (_, json)) in results)
            {
                Assert.That(json, Does.Not.Contain("imap.orlici.example").And.Not.Contain("pop.orlici.example").And.Not.Contain("tabor@orlici.example")
                    .And.Not.Contain("INBOX").And.Not.Contain(Password).And.Not.Contain("v1.").And.Not.Contain("PasswordCipher").And.Not.Contain("\"host\"")
                    .And.Not.Contain("\"username\"").And.Not.Contain("\"folder\"").And.Not.Contain("\"port\""), state);
            }
        });
    }

    // The organizer sees the same state of its download on the page of the mail settings (api/organizers/{id}/mail-status), under the same rules.
    [Test]
    public async Task TheOrganizer_SeesTheStateOfItsOwnDownload_AndNeverTheCredentialsInIt()
    {
        var none = await _factory.RegisterOrganizerAsync();
        var running = await ActiveImapAsync();
        var success = new DateTime(2026, 12, 1, 8, 30, 0, DateTimeKind.Utc);
        await SetAsync(running, m => m.LastSuccessAt = success);
        var failing = await ActiveImapAsync();
        await SetAsync(failing, m =>
        {
            m.LastErrorCategory = MailboxFailureCategories.AuthenticationFailed;
            m.ConsecutiveFailures = 3;
        });
        var notRunning = await _factory.RegisterOrganizerAsync();
        await SaveAsync(notRunning, Imap(enabled: true));
        await SetAsync(notRunning, m => m.LastErrorCategory = MailboxFailureCategories.TlsFailed);

        var results = new Dictionary<string, (OrganizerMailStatusResponse Status, string Json)>
        {
            ["none"] = await MailStatusOfAsync(none),
            ["running"] = await MailStatusOfAsync(running),
            ["failing"] = await MailStatusOfAsync(failing),
            ["notRunning"] = await MailStatusOfAsync(notRunning),
        };

        Assert.Multiple(() =>
        {
            Assert.That(results["none"].Status.MailboxState, Is.EqualTo(MailboxDownloadState.NotSet));
            Assert.That(results["running"].Status.MailboxState, Is.EqualTo(MailboxDownloadState.Running));
            Assert.That(results["running"].Status.MailboxLastSuccessAt, Is.EqualTo(success));
            Assert.That(results["failing"].Status.MailboxState, Is.EqualTo(MailboxDownloadState.Failing));
            Assert.That(results["failing"].Status.MailboxLastFailureCategory, Is.EqualTo(MailboxFailureCategories.AuthenticationFailed));
            Assert.That(results["notRunning"].Status.MailboxState, Is.EqualTo(MailboxDownloadState.NotVerified));
            Assert.That(results["notRunning"].Status.MailboxLastFailureCategory, Is.Null, "a category left over from a test is not a failure of the download");
            foreach (var (state, (_, json)) in results)
            {
                Assert.That(json, Does.Not.Contain("imap.orlici.example").And.Not.Contain("tabor@orlici.example").And.Not.Contain(Password)
                    .And.Not.Contain("PasswordCipher").And.Not.Contain("\"host\"").And.Not.Contain("\"username\""), state);
            }
        });
    }

    [Test]
    public async Task ACategoryLeftOverFromATest_IsNotShownWhileTheMailboxIsNotRunning()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await SaveAsync(organizer, Imap(enabled: true));
        await SetAsync(organizer, m => m.LastErrorCategory = MailboxFailureCategories.TlsFailed);

        var (status, _) = await MailStatusOfAsync(organizer);

        Assert.Multiple(() =>
        {
            Assert.That(status.MailboxState, Is.EqualTo(MailboxDownloadState.NotVerified));
            Assert.That(status.MailboxLastFailureCategory, Is.Null);
        });
    }

    [Test]
    public async Task AnotherOrganizer_CanDoNothingWithTheMailboxOfTheOwner()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var stranger = await _factory.RegisterOrganizerAsync();
        await SaveAsync(organizer, Imap());

        var responses = new[]
        {
            await stranger.Client.GetAsync(Url(organizer)),
            await stranger.Client.PutAsJsonAsync(Url(organizer), Imap(host: "imap.evil.example")),
            await stranger.Client.DeleteAsync(Url(organizer)),
            await stranger.Client.PostAsync(Url(organizer, "/test"), null),
            await stranger.Client.PostAsync(Url(organizer, "/poll-now"), null),
        };

        foreach (var response in responses)
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        }
        var stored = await StoredAsync(organizer);
        Assert.That(stored.Host, Is.EqualTo("imap.orlici.example"));
        Assert.That(_secrets.Decrypt(stored.PasswordCipher!), Is.EqualTo(Password));
    }

    // ==================== what may be saved ====================

    [Test]
    public async Task ANewMailbox_NeedsAPassword()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var response = await PutAsync(organizer, Imap(password: null));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.ErrorAsync(), Is.EqualTo(OrganizerMailboxService.PasswordRequiredError));
        Assert.That(await _factory.WithDbAsync(db => db.OrganizerMailboxes.AnyAsync(m => m.OrganizerId == organizer.OrganizerId)), Is.False);
    }

    [Test]
    public async Task AnEmptyPassword_KeepsTheStoredOne_WhenTheConnectionIsTheSame()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await SaveAsync(organizer, Imap());
        var before = (await StoredAsync(organizer)).PasswordCipher;

        var saved = await SaveAsync(organizer, Imap(password: "", enabled: true));

        await Assert.MultipleAsync(async () =>
        {
            Assert.That(saved.HasPassword, Is.True);
            Assert.That(saved.Enabled, Is.True);
            Assert.That((await StoredAsync(organizer)).PasswordCipher, Is.EqualTo(before));
        });
    }

    [TestCase("imap.other.example", 993, "tabor@orlici.example")]
    [TestCase("imap.orlici.example", 143, "tabor@orlici.example")]
    [TestCase("imap.orlici.example", 993, "jiny@orlici.example")]
    public async Task AChangedServerPortOrUser_AsksForThePasswordAgain_AndLeavesTheStoredMailboxAlone(string host, int port, string username)
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await SaveAsync(organizer, Imap());

        var response = await PutAsync(organizer, Imap(host: host, port: port, username: username, password: null));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.ErrorAsync(), Is.EqualTo(OrganizerMailboxService.PasswordAgainError));
        var stored = await StoredAsync(organizer);
        Assert.Multiple(() =>
        {
            Assert.That(stored.Host, Is.EqualTo("imap.orlici.example"));
            Assert.That(stored.Port, Is.EqualTo(993));
            Assert.That(stored.Username, Is.EqualTo("tabor@orlici.example"));
        });
    }

    [Test]
    public async Task AHostThatNamesThePlatformsNetwork_IsRefusedAtSaving_WithoutTheAddressInTheAnswer()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var response = await PutAsync(organizer, Imap(host: "internal.orlici.example"));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        var error = await response.ErrorAsync();
        Assert.That(error, Is.EqualTo(MailHostRejectionTexts.For(MailHostRejection.AddressNotAllowed, MailProtocol.Imap)));
        Assert.That(error, Does.Not.Contain("10.0.0.5"));
        Assert.That(await _factory.WithDbAsync(db => db.OrganizerMailboxes.AnyAsync(m => m.OrganizerId == organizer.OrganizerId)), Is.False);
    }

    [TestCase(25)]
    [TestCase(5432)]
    [TestCase(5672)]
    public async Task APortThatIsNotAnImapPort_IsRefusedAtSaving(int port)
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var response = await PutAsync(organizer, Imap(port: port));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await _factory.WithDbAsync(db => db.OrganizerMailboxes.AnyAsync(m => m.OrganizerId == organizer.OrganizerId)), Is.False);
    }

    [TestCase("imap.orlici.example/evil")]
    [TestCase("user@imap.orlici.example")]
    [TestCase("imap.orlici.example?x=1")]
    public async Task AHostThatIsNotAHostName_IsRefused(string host)
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var response = await PutAsync(organizer, Imap(host: host));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task APop3Mailbox_HasNoFolder_EvenWhenOneIsSent()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var request = Pop3();
        request.Folder = "Archiv";

        var saved = await SaveAsync(organizer, request);

        Assert.That(saved.Folder, Is.EqualTo("INBOX"));
    }

    [Test]
    public async Task AnImapFolder_IsKept_AndInboxIsNormalized()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var folder = await SaveAsync(organizer, Imap(folder: "Tabor/Prihlasky"));
        var inbox = await SaveAsync(organizer, Imap(password: "", folder: "inbox"));

        Assert.Multiple(() =>
        {
            Assert.That(folder.Folder, Is.EqualTo("Tabor/Prihlasky"));
            Assert.That(inbox.Folder, Is.EqualTo("INBOX"));
        });
    }

    [Test]
    public async Task WithoutTheKeyForPasswords_NothingCanBeSavedOrTested_AndTheOrganizerIsToldSo()
    {
        var organizer = await _noKey.RegisterOrganizerAsync();

        var get = await BodyAsync(await organizer.Client.GetAsync(Url(organizer)));
        var put = await PutAsync(organizer, Imap());
        var test = await TestAsync(organizer);

        await Assert.MultipleAsync(async () =>
        {
            Assert.That(get.Available, Is.False);
            Assert.That(put.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(await put.ErrorAsync(), Is.EqualTo(OrganizerMailboxService.UnavailableError));
            Assert.That(test.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        });
    }

    // ==================== the test and the starting point ====================

    [Test]
    public async Task TheTest_OfAMailboxThatIsSwitchedOn_RecordsTheStartingPoint_AndMakesItActive()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await SaveAsync(organizer, Imap(enabled: true));
        Assert.That((await StoredAsync(organizer)).BaselineAt, Is.Null, "nothing is downloaded before the test");

        var result = await RunTestAsync(organizer);

        var stored = await StoredAsync(organizer);
        var mailbox = await BodyAsync(await organizer.Client.GetAsync(Url(organizer)));
        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.True);
            Assert.That(result.MessageCount, Is.EqualTo(12));
            Assert.That(stored.VerifiedAt, Is.Not.Null);
            Assert.That(stored.BaselineAt, Is.Not.Null);
            Assert.That(stored.UidValidity, Is.EqualTo(77));
            Assert.That(stored.LastUid, Is.EqualTo(12));
            Assert.That(mailbox.Active, Is.True);
        });
    }

    [Test]
    public async Task TheTest_OfAMailboxThatIsSwitchedOff_VerifiesItButRecordsNoStartingPoint()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await SaveAsync(organizer, Imap());

        var result = await RunTestAsync(organizer);

        var stored = await StoredAsync(organizer);
        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.True);
            Assert.That(stored.VerifiedAt, Is.Not.Null);
            Assert.That(stored.BaselineAt, Is.Null, "the mail that comes after it is switched on is what is downloaded");
        });
    }

    [Test]
    public async Task TheTest_OfAPop3Mailbox_RecordsTheUidlsThatAreInIt()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await SaveAsync(organizer, Pop3(enabled: true));

        await RunTestAsync(organizer);

        Assert.That(await UidlsAsync(organizer), Is.EqualTo(new[] { "u1", "u2" }));
    }

    [Test]
    public async Task ASecondTest_DoesNotMoveTheStartingPoint()
    {
        var organizer = await ActiveImapAsync();
        var first = await StoredAsync(organizer);
        await SetAsync(organizer, m => m.LastUid = 40);

        await RunTestAsync(organizer);

        var second = await StoredAsync(organizer);
        Assert.Multiple(() =>
        {
            Assert.That(second.BaselineAt, Is.EqualTo(first.BaselineAt));
            Assert.That(second.LastUid, Is.EqualTo(40), "the cursor of a mailbox that is downloaded is not the test's to move");
        });
    }

    [Test]
    public async Task AFailedTest_ReturnsOnlyTheCategory_RecordsIt_AndVerifiesNothing()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await SaveAsync(organizer, Imap(host: FailingHost, enabled: true));

        var response = await TestAsync(organizer);
        var body = await response.Content.ReadAsStringAsync();

        var stored = await StoredAsync(organizer);
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(JsonDocument.Parse(body).RootElement.GetProperty("category").GetString(), Is.EqualTo(MailboxFailureCategories.AuthenticationFailed));
            Assert.That(body, Does.Not.Contain(Password));
            Assert.That(stored.VerifiedAt, Is.Null);
            Assert.That(stored.BaselineAt, Is.Null);
            Assert.That(stored.LastErrorCategory, Is.EqualTo(MailboxFailureCategories.AuthenticationFailed));
        });
    }

    [Test]
    public async Task TheTest_WithoutASavedMailbox_IsAConflict()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var response = await TestAsync(organizer);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(await response.ErrorAsync(), Is.EqualTo(OrganizerMailboxService.NothingToTestError));
    }

    [Test]
    public async Task TheTest_AsksTheServerWithTheStoredPassword_NotAnotherOne()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await SaveAsync(organizer, Imap(host: "imap.password.example"));

        await RunTestAsync(organizer);

        var request = _tester.Requests.Single(r => r.Host == "imap.password.example");
        Assert.That(request.Password, Is.EqualTo(Password));
    }

    // ==================== changing, switching off, switching on again ====================

    [Test]
    public async Task AChangedServer_StartsOver_NoStartingPointNoCursorNoTestNoUidls()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await SaveAsync(organizer, Pop3(enabled: true));
        await RunTestAsync(organizer);
        Assert.That(await UidlsAsync(organizer), Is.Not.Empty);

        var request = Pop3(enabled: true);
        request.Host = "pop.jiny.example";
        var saved = await SaveAsync(organizer, request);

        var stored = await StoredAsync(organizer);
        await Assert.MultipleAsync(async () =>
        {
            Assert.That(saved.Active, Is.False);
            Assert.That(stored.BaselineAt, Is.Null);
            Assert.That(stored.VerifiedAt, Is.Null);
            Assert.That(stored.ConsecutiveFailures, Is.Zero);
            Assert.That(await UidlsAsync(organizer), Is.Empty, "the list of the messages of the old server means nothing for the new one");
        });
    }

    [Test]
    public async Task ANewPassword_NeedsANewTest_ButKeepsTheStartingPoint()
    {
        var organizer = await ActiveImapAsync();
        var before = await StoredAsync(organizer);

        await SaveAsync(organizer, Imap(password: "Nove-heslo-2!", enabled: true));

        var stored = await StoredAsync(organizer);
        Assert.Multiple(() =>
        {
            Assert.That(stored.VerifiedAt, Is.Null, "the new password was not tested");
            Assert.That(stored.BaselineAt, Is.EqualTo(before.BaselineAt));
            Assert.That(stored.LastUid, Is.EqualTo(before.LastUid));
            Assert.That(stored.LeaseUntil, Is.Null, "a round that runs with the old password writes nothing more");
        });
    }

    [Test]
    public async Task SwitchingTheMailboxOffAndOnAgain_StartsFromTheMomentItIsSwitchedOn()
    {
        var organizer = await ActiveImapAsync();
        await SetAsync(organizer, m => m.LastUid = 40);

        var off = await SaveAsync(organizer, Imap(password: "", enabled: false));
        var on = await SaveAsync(organizer, Imap(password: "", enabled: true));

        var stored = await StoredAsync(organizer);
        Assert.Multiple(() =>
        {
            Assert.That(off.Enabled, Is.False);
            Assert.That(on.Enabled, Is.True);
            Assert.That(on.Active, Is.False, "it has to be tested again to get its new starting point");
            Assert.That(stored.BaselineAt, Is.Null);
            Assert.That(stored.LastUid, Is.Null);
            Assert.That(stored.EnabledAt, Is.Not.Null);
        });
    }

    [Test]
    public async Task AMailboxThePlatformSwitchedOff_IsSwitchedOnFromWhereItWas()
    {
        var organizer = await ActiveImapAsync();
        await SetAsync(organizer, m =>
        {
            m.LastUid = 40;
            m.Enabled = false;
            m.DisabledReason = MailboxDisabledReasons.TooManyFailures;
            m.ConsecutiveFailures = 10;
            m.LastErrorCategory = MailboxFailureCategories.ConnectionFailed;
        });
        var before = await StoredAsync(organizer);

        var on = await SaveAsync(organizer, Imap(password: "", enabled: true));

        var stored = await StoredAsync(organizer);
        Assert.Multiple(() =>
        {
            Assert.That(on.Enabled, Is.True);
            Assert.That(on.DisabledReason, Is.Null);
            Assert.That(stored.ConsecutiveFailures, Is.Zero);
            Assert.That(stored.LastErrorCategory, Is.Null);
            Assert.That(stored.BaselineAt, Is.EqualTo(before.BaselineAt), "the mail that came meanwhile is wanted");
            Assert.That(stored.LastUid, Is.EqualTo(40));
            Assert.That(stored.VerifiedAt, Is.Null, "it is tested again before it is downloaded");
        });
    }

    // The banner of a mailbox the platform switched off promises the mail that came meanwhile. A test that cleared the reason would break the promise: the
    // organizer would see the mailbox "switched off" like one of their own, and switching it on would start from zero.
    [Test]
    public async Task ATestOfAMailboxThePlatformSwitchedOff_KeepsItsReason_SoSwitchingItOnGoesOnFromWhereItWas()
    {
        var organizer = await ActiveImapAsync();
        await SetAsync(organizer, m =>
        {
            m.LastUid = 40;
            m.Enabled = false;
            m.DisabledReason = MailboxDisabledReasons.TooManyFailures;
            m.ConsecutiveFailures = 10;
            m.LastErrorCategory = MailboxFailureCategories.AuthenticationFailed;
        });
        var before = await StoredAsync(organizer);

        var tested = await RunTestAsync(organizer);
        var afterTest = await StoredAsync(organizer);
        var on = await SaveAsync(organizer, Imap(password: "", enabled: true));

        var stored = await StoredAsync(organizer);
        Assert.Multiple(() =>
        {
            Assert.That(tested.Success, Is.True);
            Assert.That(afterTest.VerifiedAt, Is.Not.Null);
            Assert.That(afterTest.DisabledReason, Is.EqualTo(MailboxDisabledReasons.TooManyFailures));
            Assert.That(afterTest.ConsecutiveFailures, Is.EqualTo(10));
            Assert.That(afterTest.LastErrorCategory, Is.EqualTo(MailboxFailureCategories.AuthenticationFailed));
            Assert.That(afterTest.BaselineAt, Is.EqualTo(before.BaselineAt));
            Assert.That(on.Enabled, Is.True);
            Assert.That(stored.BaselineAt, Is.EqualTo(before.BaselineAt), "the mail that came meanwhile is wanted");
            Assert.That(stored.LastUid, Is.EqualTo(40));
        });
    }

    [Test]
    public async Task ATestOfAMailboxThatIsSwitchedOn_EndsItsFailures()
    {
        var organizer = await ActiveImapAsync();
        await SetAsync(organizer, m =>
        {
            m.ConsecutiveFailures = 3;
            m.LastErrorCategory = MailboxFailureCategories.ConnectionFailed;
        });

        await RunTestAsync(organizer);

        var stored = await StoredAsync(organizer);
        Assert.Multiple(() =>
        {
            Assert.That(stored.ConsecutiveFailures, Is.Zero);
            Assert.That(stored.LastErrorCategory, Is.Null);
            Assert.That(stored.DisabledReason, Is.Null);
        });
    }

    // Repairing the way to the mailbox (a port) of one the platform switched off goes on from where it was, too.
    [Test]
    public async Task RepairingThePortOfAMailboxThePlatformSwitchedOff_GoesOnFromWhereItWas()
    {
        var organizer = await ActiveImapAsync();
        await SetAsync(organizer, m =>
        {
            m.LastUid = 40;
            m.Enabled = false;
            m.DisabledReason = MailboxDisabledReasons.TooManyFailures;
            m.ConsecutiveFailures = 10;
        });
        var before = await StoredAsync(organizer);
        var seen = await UidlsAsync(organizer);

        var request = Imap(password: "Nove-heslo-2!", enabled: true, port: 143);
        request.Security = OwnSmtpSecurity.StartTls;
        var on = await SaveAsync(organizer, request);

        var stored = await StoredAsync(organizer);
        Assert.Multiple(() =>
        {
            Assert.That(on.Enabled, Is.True);
            Assert.That(stored.Port, Is.EqualTo(143));
            Assert.That(stored.BaselineAt, Is.EqualTo(before.BaselineAt), "the mail that came meanwhile is wanted");
            Assert.That(stored.LastUid, Is.EqualTo(40));
            Assert.That(stored.UidValidity, Is.EqualTo(before.UidValidity));
            Assert.That(stored.VerifiedAt, Is.Null, "it is tested again before it is downloaded");
        });
    }

    // A mailbox that was saved while the key was there stays stored when the key is lost; deleting it needs no key (the card offers the button).
    [Test]
    public async Task WithoutTheKeyForPasswords_AMailboxThatWasSavedBefore_CanBeDeleted()
    {
        var organizer = await _noKey.RegisterOrganizerAsync();
        await _noKey.WithDbAsync(async db =>
        {
            db.OrganizerMailboxes.Add(new OrganizerMailbox
            {
                Id = Guid.NewGuid(),
                OrganizerId = organizer.OrganizerId!.Value,
                Host = "imap.orlici.example",
                Port = 993,
                Username = "tabor@orlici.example",
                PasswordCipher = "stored-before-the-key-was-lost",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        });

        var before = await BodyAsync(await organizer.Client.GetAsync(Url(organizer)));
        var deleted = await organizer.Client.DeleteAsync(Url(organizer));
        var after = await BodyAsync(await organizer.Client.GetAsync(Url(organizer)));

        Assert.Multiple(() =>
        {
            Assert.That(before.Available, Is.False);
            Assert.That(before.Exists, Is.True);
            Assert.That(deleted.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(after.Exists, Is.False);
        });
    }

    // ==================== a save and a round of the poller at the same time ====================

    // The poller claims a mailbox with one conditional update. A save that read the mailbox before it and writes after it would not write the lease it
    // does not know about (it changes only what it changed), so the round would go on with the old settings under the new ones. The save is against
    // the concurrency token of the row: it is a conflict and changes nothing; saving again takes the lease from the round.
    [Test]
    public async Task ASaveThatReadTheMailboxBeforeARoundClaimedIt_IsAConflict_ChangesNothing_AndTheNextSaveTakesTheLease()
    {
        var organizer = await ActiveImapAsync();
        var before = await StoredAsync(organizer);
        var lease = DateTime.UtcNow.AddMinutes(3);
        _afterRead = () => _factory.WithDbAsync(db => db.OrganizerMailboxes
            .Where(m => m.OrganizerId == organizer.OrganizerId)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.LeaseUntil, (DateTime?)lease)));

        var conflict = await PutAsync(organizer, Imap(password: "Nove-heslo-2!", enabled: true));
        _afterRead = null;
        var afterConflict = await StoredAsync(organizer);
        var saved = await PutAsync(organizer, Imap(password: "Nove-heslo-2!", enabled: true));

        var stored = await StoredAsync(organizer);
        Assert.Multiple(() =>
        {
            Assert.That(conflict.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(afterConflict.PasswordCipher, Is.EqualTo(before.PasswordCipher), "nothing of the refused save was written");
            Assert.That(afterConflict.LeaseUntil, Is.EqualTo(lease).Within(TimeSpan.FromMilliseconds(5)), "the round still holds what it claimed, with the settings it started with");
            Assert.That(saved.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(stored.PasswordCipher, Is.Not.EqualTo(before.PasswordCipher));
            Assert.That(stored.LeaseUntil, Is.Null, "the saved settings took the lease from the round, which writes nothing more");
        });
    }

    [Test]
    public async Task AConflictingSaveOfAMailboxThatStartsOver_DoesNotHaveForgottenTheSeenUidls()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await SaveAsync(organizer, Pop3(enabled: true));
        await RunTestAsync(organizer);
        var uidls = await UidlsAsync(organizer);
        Assert.That(uidls, Is.Not.Empty);
        _afterRead = () => _factory.WithDbAsync(db => db.OrganizerMailboxes
            .Where(m => m.OrganizerId == organizer.OrganizerId)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.LastPolledAt, (DateTime?)DateTime.UtcNow)));
        var request = Pop3(enabled: true);
        request.Host = "pop.jiny.example";

        var conflict = await PutAsync(organizer, request);
        _afterRead = null;

        var stored = await StoredAsync(organizer);
        await Assert.MultipleAsync(async () =>
        {
            Assert.That(conflict.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(stored.Host, Is.EqualTo("pop.orlici.example"));
            Assert.That(stored.BaselineAt, Is.Not.Null, "the mailbox did not start over");
            Assert.That(await UidlsAsync(organizer), Is.EqualTo(uidls), "forgetting them and saving are one transaction");
        });
    }

    // ==================== polling now ====================

    [Test]
    public async Task PollNow_IsAConflict_WhileTheMailboxIsNotSwitchedOnAndTested()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await SaveAsync(organizer, Imap());

        var untested = await PollNowAsync(organizer);
        await SaveAsync(organizer, Imap(password: "", enabled: true));
        var noStart = await PollNowAsync(organizer);

        await Assert.MultipleAsync(async () =>
        {
            Assert.That(untested.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(await untested.ErrorAsync(), Is.EqualTo(OrganizerMailboxService.NothingToPollError));
            Assert.That(noStart.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        });
    }

    [Test]
    public async Task PollNow_MakesTheMailboxDueAtOnce()
    {
        var organizer = await ActiveImapAsync();
        await SetAsync(organizer, m => m.NextPollAt = DateTime.UtcNow.AddMinutes(4));

        var mailbox = await BodyAsync(await PollNowAsync(organizer));

        Assert.That(mailbox.Active, Is.True);
        Assert.That((await StoredAsync(organizer)).NextPollAt, Is.LessThanOrEqualTo(DateTime.UtcNow));
    }

    [Test]
    public async Task TheTestAndPollNow_AreLimitedPerUser_AndTheBudgetOfOneOrganizerDoesNotTouchAnother()
    {
        var first = await _limited.RegisterOrganizerAsync();
        var second = await _limited.RegisterOrganizerAsync();
        await SaveAsync(first, Imap());
        await SaveAsync(second, Imap());

        var statuses = new List<HttpStatusCode>
        {
            (await TestAsync(first)).StatusCode,
            (await PollNowAsync(first)).StatusCode,
            (await TestAsync(first)).StatusCode,
        };

        Assert.That(statuses[2], Is.EqualTo(HttpStatusCode.TooManyRequests), "the budget is shared by the test and the poll");
        Assert.That((await TestAsync(second)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await first.Client.GetAsync(Url(first))).StatusCode, Is.EqualTo(HttpStatusCode.OK), "only the test and the poll are limited");
    }

    // ==================== deleting ====================

    [Test]
    public async Task Deleting_RemovesTheMailboxItsPasswordAndItsUidls_ButNotTheMailThatCame()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await SaveAsync(organizer, Pop3(enabled: true));
        await RunTestAsync(organizer);
        var mailboxId = (await StoredAsync(organizer)).Id;
        var messageId = Guid.NewGuid();
        await _factory.WithDbAsync(async db =>
        {
            db.InboundMessages.Add(new InboundMessage
            {
                Id = messageId,
                OrganizerId = organizer.OrganizerId!.Value,
                Source = InboundMessageSource.Pop3,
                Size = 10,
                RawPath = "mail/raw/2026/12/" + messageId.ToString("N") + ".eml",
                ReceivedAt = DateTime.UtcNow,
                Status = InboundMessageStatus.Failed,
                LastError = "TestLeftover",
            });
            await db.SaveChangesAsync();
        });

        var deleted = await organizer.Client.DeleteAsync(Url(organizer));
        var again = await organizer.Client.DeleteAsync(Url(organizer));

        await Assert.MultipleAsync(async () =>
        {
            Assert.That(deleted.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), "nothing to delete is what was asked for");
            Assert.That(await _factory.WithDbAsync(db => db.OrganizerMailboxes.AnyAsync(m => m.Id == mailboxId)), Is.False);
            Assert.That(await _factory.WithDbAsync(db => db.OrganizerMailboxSeenUids.AnyAsync(u => u.MailboxId == mailboxId)), Is.False);
            Assert.That(await _factory.WithDbAsync(db => db.InboundMessages.AnyAsync(m => m.Id == messageId)), Is.True);
            Assert.That((await BodyAsync(await organizer.Client.GetAsync(Url(organizer)))).Exists, Is.False);
        });
    }
}
