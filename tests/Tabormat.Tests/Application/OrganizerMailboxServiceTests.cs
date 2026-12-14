using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Application;

/// <summary>
/// The own mailbox of an organizer (E5, D-100): what the API accepts, who may use it (the owner only, the admin never), what it never returns, when the
/// test is lost and where the download starts. Over a fake repository that keeps the conditional updates of the real one.
/// </summary>
[TestFixture]
public class OrganizerMailboxServiceTests
{
    private static readonly DateTime Now = new(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);
    private static readonly string Key = Convert.ToBase64String(Enumerable.Repeat((byte)7, 32).ToArray());
    private static readonly string OtherKey = Convert.ToBase64String(Enumerable.Repeat((byte)9, 32).ToArray());
    private const string Password = "Heslo-schránky-1!";

    private readonly Guid _ownerUserId = Guid.NewGuid();
    private Organizer _organizer = null!;
    private FakeMailboxRepository _mailboxes = null!;
    private Mock<IOrganizerRepository> _organizers = null!;
    private Mock<IMailboxTester> _tester = null!;
    private Mock<IExternalMailHostPolicy> _hostPolicy = null!;
    private Mock<IMailboxPollSignal> _signal = null!;
    private SecretProtector _secrets = null!;
    private ListLogger _logger = null!;
    private List<(MailboxConnection Connection, bool IncludeBaseline)> _tests = null!;
    private MailboxTestResult _testResult = null!;
    private Action? _duringTest;

    [SetUp]
    public void SetUp()
    {
        _organizer = new Organizer
        {
            Id = Guid.NewGuid(), UserId = _ownerUserId, OrganizationName = "Orlíci Jihlava z. s.", ContactEmail = "info@orlici.example"
        };
        _organizers = new Mock<IOrganizerRepository>();
        _organizers.Setup(r => r.GetByIdAsync(_organizer.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_organizer);

        _mailboxes = new FakeMailboxRepository();
        _secrets = new SecretProtector(Options.Create(new MailSecretsSettings { Key = Key }));
        _logger = new ListLogger();

        _hostPolicy = new Mock<IExternalMailHostPolicy>();
        _hostPolicy.Setup(p => p.ValidateAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<MailProtocol>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string host, int port, MailProtocol _, CancellationToken _) => new ValidatedMailEndpoint(host, port, []));

        _signal = new Mock<IMailboxPollSignal>();
        _testResult = MailboxTestResult.Passed(3, new MailboxBaseline(77, 5, ["u1", "u2", "u3"]));
        _duringTest = null;
        _tests = [];
        _tester = new Mock<IMailboxTester>();
        _tester.Setup(t => t.TestAsync(It.IsAny<MailboxConnection>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((MailboxConnection connection, bool includeBaseline, CancellationToken _) =>
            {
                _tests.Add((connection, includeBaseline));
                _duringTest?.Invoke();
                return _testResult;
            });
    }

    private OrganizerMailboxService CreateService(ISecretProtector? secrets = null) => new(
        _organizers.Object, _mailboxes, _tester.Object, secrets ?? _secrets, _hostPolicy.Object, _signal.Object,
        Options.Create(new MailboxPollingSettings { MaxMessageSizeMB = 25 }),
        new FakeTimeProvider(new DateTimeOffset(Now)), _logger.ForService());

    private static ISecretProtector NoKey() => new SecretProtector(Options.Create(new MailSecretsSettings()));

    private static UpdateMailboxRequest Imap(
        string host = "imap.orlici.example", int port = 993, string username = "tabor@orlici.example", string? password = Password,
        OwnSmtpSecurity security = OwnSmtpSecurity.SslOnConnect, string? folder = null, bool enabled = false,
        MailboxProtocol protocol = MailboxProtocol.Imap) => new()
    {
        Protocol = protocol, Host = host, Port = port, Username = username, Password = password, Security = security, Folder = folder, Enabled = enabled
    };

    private async Task<MailboxResponse> SaveAsync(UpdateMailboxRequest request, ISecretProtector? secrets = null)
    {
        var (response, error, status) = await CreateService(secrets).UpdateAsync(_organizer.Id, _ownerUserId, false, request);
        Assert.That(status, Is.EqualTo(200), error);
        return response!;
    }

    private async Task<MailboxTestResponse> TestAsync()
    {
        var (response, error, status) = await CreateService().TestAsync(_organizer.Id, _ownerUserId, false);
        Assert.That(status, Is.EqualTo(200), error);
        return response!;
    }

    // ==================== who may use it ====================

    [Test]
    public async Task Get_NoMailbox_SaysSoAndWhetherThePlatformCanStorePasswords()
    {
        var (response, _, status) = await CreateService().GetAsync(_organizer.Id, _ownerUserId, false);
        var (unavailable, _, _) = await CreateService(NoKey()).GetAsync(_organizer.Id, _ownerUserId, false);

        Assert.That(status, Is.EqualTo(200));
        Assert.Multiple(() =>
        {
            Assert.That(response!.Exists, Is.False);
            Assert.That(response.Available, Is.True);
            Assert.That(response.MaxMessageSizeMb, Is.EqualTo(25));
            Assert.That(unavailable!.Available, Is.False);
        });
    }

    [Test]
    public async Task EveryCall_ForTheAdmin_IsRefused_EvenTheRead()
    {
        var admin = Guid.NewGuid();
        var service = CreateService();
        await SaveAsync(Imap());

        var results = new[]
        {
            (await service.GetAsync(_organizer.Id, admin, true)).StatusCode,
            (await service.UpdateAsync(_organizer.Id, admin, true, Imap())).StatusCode,
            (await service.DeleteAsync(_organizer.Id, admin, true)).StatusCode,
            (await service.TestAsync(_organizer.Id, admin, true)).StatusCode,
            (await service.PollNowAsync(_organizer.Id, admin, true)).StatusCode,
        };

        Assert.Multiple(() =>
        {
            Assert.That(results, Is.All.EqualTo(403));
            Assert.That(_tests, Is.Empty, "nothing is connected on behalf of the organizer");
            Assert.That(_mailboxes.Stored, Is.Not.Null, "nothing was deleted");
        });
    }

    [Test]
    public async Task EveryCall_ForAnotherOrganizer_IsRefused()
    {
        var stranger = Guid.NewGuid();
        var service = CreateService();
        await SaveAsync(Imap());

        var results = new[]
        {
            (await service.GetAsync(_organizer.Id, stranger, false)).StatusCode,
            (await service.UpdateAsync(_organizer.Id, stranger, false, Imap())).StatusCode,
            (await service.DeleteAsync(_organizer.Id, stranger, false)).StatusCode,
            (await service.TestAsync(_organizer.Id, stranger, false)).StatusCode,
            (await service.PollNowAsync(_organizer.Id, stranger, false)).StatusCode,
        };

        Assert.That(results, Is.All.EqualTo(403));
    }

    [Test]
    public async Task UnknownOrganizer_IsNotFound()
    {
        var (_, _, status) = await CreateService().GetAsync(Guid.NewGuid(), _ownerUserId, false);

        Assert.That(status, Is.EqualTo(404));
    }

    // ==================== Update ====================

    [Test]
    public async Task Update_SavesTheMailbox_AndNeverReturnsThePassword()
    {
        var response = await SaveAsync(Imap(folder: "Tábor"));

        Assert.Multiple(() =>
        {
            Assert.That(response.Exists, Is.True);
            Assert.That(response.HasPassword, Is.True);
            Assert.That(response.Host, Is.EqualTo("imap.orlici.example"));
            Assert.That(response.Folder, Is.EqualTo("Tábor"));
            Assert.That(response.Enabled, Is.False);
            Assert.That(response.Active, Is.False);
            Assert.That(JsonSerializer.Serialize(response), Does.Not.Contain(Password).And.Not.Contain("v1."));
            Assert.That(_mailboxes.Stored!.PasswordCipher, Is.Not.EqualTo(Password).And.Not.Contain(Password));
            Assert.That(_secrets.Decrypt(_mailboxes.Stored.PasswordCipher!), Is.EqualTo(Password));
        });
    }

    [Test]
    public async Task Update_NormalizesTheHost_TheUsername_AndTheFolderOfTheInbox()
    {
        var response = await SaveAsync(Imap(host: "  IMAP.Orlici.Example ", username: "  tabor@orlici.example ", folder: "inbox"));

        Assert.Multiple(() =>
        {
            Assert.That(response.Host, Is.EqualTo("imap.orlici.example"));
            Assert.That(response.Username, Is.EqualTo("tabor@orlici.example"));
            Assert.That(response.Folder, Is.EqualTo("INBOX"));
        });
    }

    [Test]
    public async Task Update_Pop3_HasNoFolder()
    {
        var response = await SaveAsync(Imap(port: 995, protocol: MailboxProtocol.Pop3, folder: "Cokoliv"));

        Assert.That(response.Folder, Is.EqualTo("INBOX"));
    }

    [Test]
    public async Task Update_NewMailboxWithoutAPassword_IsRefused()
    {
        var (_, error, status) = await CreateService().UpdateAsync(_organizer.Id, _ownerUserId, false, Imap(password: null));

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(OrganizerMailboxService.PasswordRequiredError));
    }

    [Test]
    public async Task Update_WithoutAPassword_KeepsTheStoredOne_WhenTheConnectionIsTheSame()
    {
        await SaveAsync(Imap());
        var cipher = _mailboxes.Stored!.PasswordCipher;

        var response = await SaveAsync(Imap(password: null, folder: "INBOX"));

        Assert.Multiple(() =>
        {
            Assert.That(response.HasPassword, Is.True);
            Assert.That(_mailboxes.Stored.PasswordCipher, Is.EqualTo(cipher));
        });
    }

    // The stored password goes only to the server it was entered for: a changed server, port, security or user asks for it again.
    [TestCase("host")]
    [TestCase("port")]
    [TestCase("security")]
    [TestCase("username")]
    [TestCase("protocol")]
    public async Task Update_WithoutAPassword_ForAnotherConnection_AsksForThePasswordAgain(string changed)
    {
        await SaveAsync(Imap());
        var cipher = _mailboxes.Stored!.PasswordCipher;
        var request = changed switch
        {
            "host" => Imap(host: "imap.jiny.example", password: null),
            "port" => Imap(port: 143, password: null),
            "security" => Imap(security: OwnSmtpSecurity.StartTls, password: null),
            "username" => Imap(username: "jiny@orlici.example", password: null),
            _ => Imap(port: 995, protocol: MailboxProtocol.Pop3, password: null)
        };

        var (_, error, status) = await CreateService().UpdateAsync(_organizer.Id, _ownerUserId, false, request);

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(400));
            Assert.That(error, Is.EqualTo(OrganizerMailboxService.PasswordAgainError));
            Assert.That(_mailboxes.Stored!.PasswordCipher, Is.EqualTo(cipher));
            Assert.That(_mailboxes.Stored.Host, Is.EqualTo("imap.orlici.example"), "nothing was saved");
        });
    }

    [Test]
    public async Task Update_WithoutTheKey_IsConflict()
    {
        var (_, error, status) = await CreateService(NoKey()).UpdateAsync(_organizer.Id, _ownerUserId, false, Imap());

        Assert.That(status, Is.EqualTo(409));
        Assert.That(error, Is.EqualTo(OrganizerMailboxService.UnavailableError));
        Assert.That(_mailboxes.Stored, Is.Null);
    }

    [Test]
    public async Task Update_AHostThePolicyRefuses_IsRefusedWithTheTextOfTheProtocol()
    {
        _hostPolicy.Setup(p => p.ValidateAsync("imap.orlici.example", 25, MailProtocol.Imap, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new MailHostNotAllowedException(MailHostRejection.PortNotAllowed));

        var (_, error, status) = await CreateService().UpdateAsync(_organizer.Id, _ownerUserId, false, Imap(port: 25));

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(400));
            Assert.That(error, Does.Contain("IMAP").And.Contain("993").And.Contain("143"));
            Assert.That(_mailboxes.Stored, Is.Null);
        });
    }

    [Test]
    public async Task Update_Pop3_ChecksThePortAgainstPop3()
    {
        await SaveAsync(Imap(port: 995, protocol: MailboxProtocol.Pop3));

        _hostPolicy.Verify(p => p.ValidateAsync("imap.orlici.example", 995, MailProtocol.Pop3, It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestCase("", 993, "tabor@orlici.example")]
    [TestCase("imap orlici.example", 993, "tabor@orlici.example")]
    [TestCase("imap.orlici.example/x", 993, "tabor@orlici.example")]
    [TestCase("imap.orlici.example", 0, "tabor@orlici.example")]
    [TestCase("imap.orlici.example", 70000, "tabor@orlici.example")]
    [TestCase("imap.orlici.example", 993, "")]
    [TestCase("imap.orlici.example", 993, "tabor\n@orlici.example")]
    public async Task Update_InvalidValues_AreRefused(string host, int port, string username)
    {
        var (_, _, status) = await CreateService().UpdateAsync(_organizer.Id, _ownerUserId, false, Imap(host: host, port: port, username: username));

        Assert.That(status, Is.EqualTo(400));
        Assert.That(_mailboxes.Stored, Is.Null);
    }

    [Test]
    public async Task Update_Enabling_ClearsTheTest_AndNothingIsActiveUntilTheNextPassedTest()
    {
        await SaveAsync(Imap());
        await TestAsync();
        Assert.That(_mailboxes.Stored!.VerifiedAt, Is.Not.Null);

        var response = await SaveAsync(Imap(password: null, enabled: true));

        Assert.Multiple(() =>
        {
            Assert.That(response.Enabled, Is.True);
            Assert.That(response.Active, Is.False);
            Assert.That(response.VerifiedAt, Is.Null);
            Assert.That(response.EnabledAt, Is.EqualTo(Now));
            Assert.That(_mailboxes.Stored!.BaselineAt, Is.Null);
        });
    }

    [Test]
    public async Task Update_AnotherUser_StartsOver_AndForgetsTheSeenMessages()
    {
        await SaveAsync(Imap(enabled: true));
        await TestAsync();
        _mailboxes.Stored!.LastSuccessAt = Now;
        _mailboxes.Stored.SkippedTooLargeCount = 4;
        Assert.That(_mailboxes.Stored.BaselineAt, Is.Not.Null);

        await SaveAsync(Imap(username: "jiny@orlici.example", enabled: true));

        Assert.Multiple(() =>
        {
            var stored = _mailboxes.Stored!;
            Assert.That(stored.BaselineAt, Is.Null);
            Assert.That(stored.LastUid, Is.Null);
            Assert.That(stored.UidValidity, Is.Null);
            Assert.That(stored.LastSuccessAt, Is.Null);
            Assert.That(stored.SkippedTooLargeCount, Is.Zero);
            Assert.That(stored.VerifiedAt, Is.Null);
            Assert.That(_mailboxes.SeenCleared, Is.EqualTo(1));
        });
    }

    // The moment the cursor was last restarted for a renumbered folder is what lets the rounds tell a renumbering from a server that does it all the time.
    [Test]
    public async Task Update_StartingOver_ForgetsTheLastRestartOfTheCursor()
    {
        await SaveAsync(Imap(enabled: true));
        _mailboxes.Stored!.UidValidityResetAt = Now;

        await SaveAsync(Imap(username: "jiny@orlici.example", enabled: true));

        Assert.That(_mailboxes.Stored!.UidValidityResetAt, Is.Null);
    }

    [Test]
    public async Task Update_AnotherPassword_KeepsTheLastRestartOfTheCursor()
    {
        await SaveAsync(Imap(enabled: true));
        await TestAsync();
        _mailboxes.Stored!.UidValidityResetAt = Now;

        await SaveAsync(Imap(password: "Nove-heslo-2!", enabled: true));

        Assert.That(_mailboxes.Stored!.UidValidityResetAt, Is.EqualTo(Now));
    }

    [Test]
    public async Task Update_SwitchingOnAMailboxThePlatformSwitchedOff_GivesTheCursorAnotherRestart()
    {
        await SaveAsync(Imap(enabled: true));
        await TestAsync();
        var stored = _mailboxes.Stored!;
        stored.Enabled = false;
        stored.DisabledReason = MailboxDisabledReasons.TooManyFailures;
        stored.UidValidityResetAt = Now;

        await SaveAsync(Imap(password: null, enabled: true));

        Assert.Multiple(() =>
        {
            Assert.That(stored.BaselineAt, Is.Not.Null, "it goes on from where it was");
            Assert.That(stored.UidValidityResetAt, Is.Null, "the organizer started it again, so the server that renumbered meanwhile is read from the last day once more");
        });
    }

    [Test]
    public async Task Delete_OfAMailbox_IsOneStatement_AndOfNoMailboxIsStillNoContent()
    {
        await SaveAsync(Imap(enabled: true));

        var service = CreateService();
        var deleted = await service.DeleteAsync(_organizer.Id, _ownerUserId, false);
        var again = await service.DeleteAsync(_organizer.Id, _ownerUserId, false);

        Assert.Multiple(() =>
        {
            Assert.That(deleted.StatusCode, Is.EqualTo(204));
            Assert.That(again.StatusCode, Is.EqualTo(204));
            Assert.That(_mailboxes.Stored, Is.Null);
        });
    }

    [Test]
    public async Task Update_AnotherProtocol_StartsOver()
    {
        await SaveAsync(Imap(enabled: true));
        await TestAsync();

        await SaveAsync(Imap(port: 995, protocol: MailboxProtocol.Pop3, enabled: true));

        Assert.That(_mailboxes.Stored!.BaselineAt, Is.Null);
    }

    // The UIDLs of a POP3 server mean nothing on another one: everything on it would be new.
    [Test]
    public async Task Update_AnotherServerOfAPop3Mailbox_StartsOver_AndForgetsTheSeenMessages()
    {
        await SaveAsync(Imap(host: "pop.orlici.example", port: 995, protocol: MailboxProtocol.Pop3, enabled: true));
        await TestAsync();
        Assert.That(_mailboxes.Stored!.BaselineAt, Is.Not.Null);

        await SaveAsync(Imap(host: "pop.jiny.example", port: 995, protocol: MailboxProtocol.Pop3, enabled: true));

        Assert.Multiple(() =>
        {
            Assert.That(_mailboxes.Stored!.BaselineAt, Is.Null);
            Assert.That(_mailboxes.SeenCleared, Is.EqualTo(1));
        });
    }

    // The mail that came while a mailbox did not work is wanted when what is repaired is the way to it (a wrong port, a server that moved to TLS): it is the same
    // mailbox. For IMAP that holds for the server too, because the UIDVALIDITY of the folder tells the rounds when it is another one after all.
    [TestCase("host")]
    [TestCase("port")]
    [TestCase("security")]
    public async Task Update_ARepairedServerPortOrSecurityOfAnImapMailbox_KeepsTheStartingPointAndTheCursor(string repaired)
    {
        await SaveAsync(Imap(enabled: true));
        await TestAsync();
        var stored = _mailboxes.Stored!;
        stored.LastUid = 120;
        stored.LastSuccessAt = Now;
        stored.UidValidityResetAt = Now;
        var baseline = stored.BaselineAt;
        var request = repaired switch
        {
            "host" => Imap(host: "imap.jiny.example", password: "Nove-heslo-2!", enabled: true),
            "port" => Imap(port: 143, password: "Nove-heslo-2!", enabled: true),
            _ => Imap(security: OwnSmtpSecurity.StartTls, password: "Nove-heslo-2!", enabled: true)
        };

        await SaveAsync(request);
        await TestAsync();

        Assert.Multiple(() =>
        {
            Assert.That(stored.BaselineAt, Is.EqualTo(baseline));
            Assert.That((stored.UidValidity, stored.LastUid, stored.LastSuccessAt), Is.EqualTo(((long?)77, (long?)120, (DateTime?)Now)));
            Assert.That(stored.VerifiedAt, Is.EqualTo(Now), "it was tested again");
            Assert.That(_tests.Last().IncludeBaseline, Is.False, "and the test records no new starting point");
            Assert.That(stored.UidValidityResetAt, Is.Null, "the server that is named now may number its folder differently");
            Assert.That(_mailboxes.SeenCleared, Is.Zero);
        });
    }

    [Test]
    public async Task Update_RepairingThePortOfAMailboxThePlatformSwitchedOff_GoesOnFromWhereItWas()
    {
        await SaveAsync(Imap(enabled: true));
        await TestAsync();
        var stored = _mailboxes.Stored!;
        stored.LastUid = 120;
        stored.Enabled = false;
        stored.DisabledReason = MailboxDisabledReasons.TooManyFailures;
        stored.ConsecutiveFailures = 10;
        var baseline = stored.BaselineAt;

        var response = await SaveAsync(Imap(port: 143, password: "Nove-heslo-2!", enabled: true));

        Assert.Multiple(() =>
        {
            Assert.That(response.Enabled, Is.True);
            Assert.That(response.DisabledReason, Is.Null);
            Assert.That(stored.BaselineAt, Is.EqualTo(baseline), "the mail that came meanwhile is wanted");
            Assert.That(stored.LastUid, Is.EqualTo(120));
            Assert.That(_mailboxes.SeenCleared, Is.Zero);
        });
    }

    [Test]
    public async Task Update_AnotherFolder_StartsOver()
    {
        await SaveAsync(Imap(enabled: true));
        await TestAsync();

        await SaveAsync(Imap(password: null, folder: "Tábor", enabled: true));

        Assert.That(_mailboxes.Stored!.BaselineAt, Is.Null);
    }

    [Test]
    public async Task Update_SwitchingItOffAndOnAgain_StartsOver_SoWhatCameMeanwhileIsNotDownloaded()
    {
        await SaveAsync(Imap(enabled: true));
        await TestAsync();
        await SaveAsync(Imap(password: null, enabled: false));
        Assert.That(_mailboxes.Stored!.BaselineAt, Is.Not.Null, "switching off keeps the starting point");

        await SaveAsync(Imap(password: null, enabled: true));

        Assert.That(_mailboxes.Stored!.BaselineAt, Is.Null);
    }

    [Test]
    public async Task Update_NewPasswordOnly_KeepsTheStartingPoint_ButLosesTheTest()
    {
        await SaveAsync(Imap(enabled: true));
        await TestAsync();
        var baseline = _mailboxes.Stored!.BaselineAt;

        await SaveAsync(Imap(password: "Nove-heslo-2!", enabled: true));

        Assert.Multiple(() =>
        {
            Assert.That(_mailboxes.Stored!.BaselineAt, Is.EqualTo(baseline));
            Assert.That(_mailboxes.Stored.VerifiedAt, Is.Null);
            Assert.That(_mailboxes.Stored.LeaseUntil, Is.Null, "a round that is running with the old password stops writing");
        });
    }

    [Test]
    public async Task Update_EnablingAMailboxThePlatformSwitchedOff_GoesOnFromWhereItWas()
    {
        await SaveAsync(Imap(enabled: true));
        await TestAsync();
        var stored = _mailboxes.Stored!;
        stored.LastUid = 120;
        stored.Enabled = false;
        stored.DisabledReason = MailboxDisabledReasons.TooManyFailures;
        stored.ConsecutiveFailures = 10;
        stored.LastErrorCategory = MailboxFailureCategories.AuthenticationFailed;
        var baseline = stored.BaselineAt;

        var response = await SaveAsync(Imap(password: null, enabled: true));

        Assert.Multiple(() =>
        {
            Assert.That(response.Enabled, Is.True);
            Assert.That(response.DisabledReason, Is.Null);
            Assert.That(response.ConsecutiveFailures, Is.Zero);
            Assert.That(response.LastErrorCategory, Is.Null);
            Assert.That(stored.BaselineAt, Is.EqualTo(baseline), "the mail that came meanwhile is wanted");
            Assert.That(stored.LastUid, Is.EqualTo(120));
            Assert.That(stored.VerifiedAt, Is.Null, "but it must pass a test again before anything is downloaded");
        });
    }

    [Test]
    public async Task Update_SwitchingItOff_ClearsTheReasonAndTheSchedule()
    {
        await SaveAsync(Imap(enabled: true));
        await TestAsync();
        _mailboxes.Stored!.NextPollAt = Now;
        _mailboxes.Stored.LeaseUntil = Now.AddMinutes(3);

        await SaveAsync(Imap(password: null, enabled: false));

        Assert.Multiple(() =>
        {
            Assert.That(_mailboxes.Stored!.NextPollAt, Is.Null);
            Assert.That(_mailboxes.Stored.LeaseUntil, Is.Null, "the rest of a running round stores nothing");
        });
    }

    // ==================== Delete ====================

    [Test]
    public async Task Delete_RemovesTheMailbox_AndIsIdempotent()
    {
        await SaveAsync(Imap());

        var first = await CreateService().DeleteAsync(_organizer.Id, _ownerUserId, false);
        var second = await CreateService().DeleteAsync(_organizer.Id, _ownerUserId, false);

        Assert.Multiple(() =>
        {
            Assert.That((first.Error, first.StatusCode), Is.EqualTo(((string?)null, 204)));
            Assert.That((second.Error, second.StatusCode), Is.EqualTo(((string?)null, 204)));
            Assert.That(_mailboxes.Stored, Is.Null);
        });
    }

    // ==================== Test ====================

    [Test]
    public async Task Test_WithoutAMailbox_IsConflict_AndConnectsNowhere()
    {
        var (_, error, status) = await CreateService().TestAsync(_organizer.Id, _ownerUserId, false);

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(409));
            Assert.That(error, Is.EqualTo(OrganizerMailboxService.NothingToTestError));
            Assert.That(_tests, Is.Empty);
        });
    }

    [Test]
    public async Task Test_WithoutTheKey_IsConflict()
    {
        await SaveAsync(Imap());

        var (_, _, status) = await CreateService(NoKey()).TestAsync(_organizer.Id, _ownerUserId, false);

        Assert.That(status, Is.EqualTo(409));
    }

    [Test]
    public async Task Test_ConnectsWithTheStoredPassword_ToTheSavedServer()
    {
        await SaveAsync(Imap(folder: "Tábor"));

        var response = await TestAsync();

        var (connection, _) = _tests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(response.Success, Is.True);
            Assert.That(response.MessageCount, Is.EqualTo(3));
            Assert.That(response.VerifiedAt, Is.EqualTo(Now));
            Assert.That((connection.Host, connection.Port, connection.Username, connection.Password, connection.Folder),
                Is.EqualTo(("imap.orlici.example", 993, "tabor@orlici.example", Password, "Tábor")));
            Assert.That(_mailboxes.Stored!.VerifiedAt, Is.EqualTo(Now));
        });
    }

    [Test]
    public async Task Test_OfAMailboxThatIsOff_RecordsNoStartingPoint()
    {
        await SaveAsync(Imap(enabled: false));

        await TestAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_tests.Single().IncludeBaseline, Is.False);
            Assert.That(_mailboxes.Stored!.BaselineAt, Is.Null);
            Assert.That(_mailboxes.Stored.VerifiedAt, Is.Not.Null);
        });
    }

    [Test]
    public async Task Test_OfAnEnabledMailbox_RecordsTheStartingPoint_AndItBecomesActive()
    {
        await SaveAsync(Imap(enabled: true));

        await TestAsync();

        var stored = _mailboxes.Stored!;
        var (response, _, _) = await CreateService().GetAsync(_organizer.Id, _ownerUserId, false);
        Assert.Multiple(() =>
        {
            Assert.That(_tests.Single().IncludeBaseline, Is.True);
            Assert.That(stored.BaselineAt, Is.EqualTo(Now));
            Assert.That(stored.UidValidity, Is.EqualTo(77));
            Assert.That(stored.LastUid, Is.EqualTo(5));
            Assert.That(response!.Active, Is.True);
            _signal.Verify(s => s.Notify(), Times.Once);
        });
    }

    [Test]
    public async Task Test_OfAnEnabledPop3Mailbox_RecordsTheUidlsAsSeen()
    {
        await SaveAsync(Imap(port: 995, protocol: MailboxProtocol.Pop3, enabled: true));
        _testResult = MailboxTestResult.Passed(2, new MailboxBaseline(null, null, ["a", "b"]));

        await TestAsync();

        Assert.That(_mailboxes.SeenUidls, Is.EquivalentTo(new[] { "a", "b" }));
    }

    // A test of a mailbox that is downloaded already must not move the starting point: what came since would never be downloaded.
    [Test]
    public async Task Test_OfAMailboxThatIsDownloaded_DoesNotMoveTheStartingPoint()
    {
        await SaveAsync(Imap(enabled: true));
        await TestAsync();
        _mailboxes.Stored!.LastUid = 40;
        _testResult = MailboxTestResult.Passed(9, new MailboxBaseline(77, 99, []));

        await TestAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_tests.Last().IncludeBaseline, Is.False);
            Assert.That(_mailboxes.Stored!.LastUid, Is.EqualTo(40));
        });
    }

    [Test]
    public async Task Test_AFailure_IsACategory_NeverVerifies_AndIsRemembered()
    {
        await SaveAsync(Imap(enabled: true));
        _testResult = MailboxTestResult.Failed(MailboxFailureCategories.AuthenticationFailed);

        var response = await TestAsync();

        Assert.Multiple(() =>
        {
            Assert.That(response.Success, Is.False);
            Assert.That(response.Category, Is.EqualTo(MailboxFailureCategories.AuthenticationFailed));
            Assert.That(_mailboxes.Stored!.VerifiedAt, Is.Null);
            Assert.That(_mailboxes.Stored.BaselineAt, Is.Null);
            Assert.That(_mailboxes.Stored.LastErrorCategory, Is.EqualTo(MailboxFailureCategories.AuthenticationFailed));
        });
    }

    [Test]
    public async Task Test_ThatFindsTheMailboxChangedMeanwhile_VerifiesNothing()
    {
        await SaveAsync(Imap(enabled: true));
        _duringTest = () => _mailboxes.Stored!.Host = "imap.jiny.example";

        var (response, error, status) = await CreateService().TestAsync(_organizer.Id, _ownerUserId, false);

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(409));
            Assert.That(error, Is.EqualTo(OrganizerMailboxService.ChangedMeanwhileError));
            Assert.That(response, Is.Null);
            Assert.That(_mailboxes.Stored!.VerifiedAt, Is.Null);
            Assert.That(_mailboxes.Stored.BaselineAt, Is.Null);
        });
    }

    [Test]
    public async Task Test_ThatCannotReadTheStoredPassword_AsksForItAgain_AndConnectsNowhere()
    {
        await SaveAsync(Imap());
        var otherKey = new SecretProtector(Options.Create(new MailSecretsSettings { Key = OtherKey }));

        var (_, error, status) = await CreateService(otherKey).TestAsync(_organizer.Id, _ownerUserId, false);

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(409));
            Assert.That(error, Is.EqualTo(OrganizerMailboxService.PasswordUnreadableError));
            Assert.That(_tests, Is.Empty);
        });
    }

    // ==================== PollNow ====================

    [Test]
    public async Task PollNow_OfAMailboxThatIsNotDownloaded_IsConflict()
    {
        await SaveAsync(Imap(enabled: true));

        var (_, error, status) = await CreateService().PollNowAsync(_organizer.Id, _ownerUserId, false);

        Assert.That(status, Is.EqualTo(409));
        Assert.That(error, Is.EqualTo(OrganizerMailboxService.NothingToPollError));
        _signal.Verify(s => s.Notify(), Times.Never);
    }

    [Test]
    public async Task PollNow_OfAMailboxThatIsDownloaded_MakesItDueAndWakesTheDownload()
    {
        await SaveAsync(Imap(enabled: true));
        await TestAsync();
        _signal.Invocations.Clear();

        var (response, _, status) = await CreateService().PollNowAsync(_organizer.Id, _ownerUserId, false);

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(200));
            Assert.That(response!.Active, Is.True);
            Assert.That(_mailboxes.Stored!.NextPollAt, Is.EqualTo(Now));
            _signal.Verify(s => s.Notify(), Times.Once);
        });
    }

    // ==================== the password never leaves ====================

    [Test]
    public async Task ThePassword_IsInNoLogLine_NoResponseAndNoExceptionOfAnyCall()
    {
        var service = CreateService();
        var responses = new List<object?>
        {
            (await service.UpdateAsync(_organizer.Id, _ownerUserId, false, Imap(enabled: true))).Response,
            (await service.TestAsync(_organizer.Id, _ownerUserId, false)).Response,
            (await service.GetAsync(_organizer.Id, _ownerUserId, false)).Response,
            (await service.PollNowAsync(_organizer.Id, _ownerUserId, false)).Response,
        };
        _testResult = MailboxTestResult.Failed(MailboxFailureCategories.TlsFailed);
        responses.Add((await service.TestAsync(_organizer.Id, _ownerUserId, false)).Response);

        Assert.Multiple(() =>
        {
            Assert.That(JsonSerializer.Serialize(responses), Does.Not.Contain(Password));
            Assert.That(_logger.Text, Does.Not.Contain(Password));
            Assert.That(_logger.Text, Does.Not.Contain(_mailboxes.Stored!.PasswordCipher!));
        });
    }

    private sealed class FakeMailboxRepository : IOrganizerMailboxRepository
    {
        public OrganizerMailbox? Stored { get; private set; }

        public int SeenCleared { get; private set; }

        public List<string> SeenUidls { get; } = [];

        public Task<OrganizerMailbox?> GetByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default) => Task.FromResult(Stored);

        public Task<OrganizerMailbox?> GetReadOnlyByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default) => Task.FromResult(Stored);

        public Task AddAsync(OrganizerMailbox mailbox, CancellationToken cancellationToken = default)
        {
            Stored = mailbox;
            return Task.CompletedTask;
        }

        public Task<bool> DeleteByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default)
        {
            var existed = Stored is not null;
            Stored = null;
            return Task.FromResult(existed);
        }

        public Task SaveChangesClearingSeenUidsAsync(Guid mailboxId, CancellationToken cancellationToken = default)
        {
            SeenCleared++;
            SeenUidls.Clear();
            return Task.CompletedTask;
        }

        public Task SaveChangesAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<bool> MarkVerifiedAsync(
            Guid organizerId, MailboxTestedDetails tested, DateTime verifiedAt, MailboxBaseline? baseline, CancellationToken cancellationToken = default)
        {
            if (!Matches(tested))
            {
                return Task.FromResult(false);
            }

            var stored = Stored!;
            stored.VerifiedAt = verifiedAt;
            if (stored.DisabledReason is null)
            {
                stored.LastErrorCategory = null;
                stored.ConsecutiveFailures = 0;
            }

            if (baseline is not null && stored is { Enabled: true, BaselineAt: null })
            {
                stored.BaselineAt = verifiedAt;
                stored.UidValidity = baseline.UidValidity;
                stored.LastUid = baseline.LastUid;
                stored.NextPollAt = null;
                SeenUidls.Clear();
                SeenUidls.AddRange(baseline.Uidls);
            }

            return Task.FromResult(true);
        }

        public Task<bool> RecordTestFailureAsync(
            Guid organizerId, MailboxTestedDetails tested, string category, CancellationToken cancellationToken = default)
        {
            if (!Matches(tested))
            {
                return Task.FromResult(false);
            }

            Stored!.LastErrorCategory = category;
            return Task.FromResult(true);
        }

        public Task<bool> RequestPollAsync(Guid organizerId, DateTime now, CancellationToken cancellationToken = default)
        {
            if (Stored is { Enabled: true, VerifiedAt: not null, BaselineAt: not null })
            {
                Stored.NextPollAt = now;
                return Task.FromResult(true);
            }

            return Task.FromResult(false);
        }

        private bool Matches(MailboxTestedDetails tested) =>
            Stored is { } s && s.Protocol == tested.Protocol && s.Host == tested.Host && s.Port == tested.Port && s.Security == tested.Security
            && s.Username == tested.Username && s.Folder == tested.Folder && s.PasswordCipher == tested.PasswordCipher;
    }

    // Keeps everything that is logged, with the arguments, so that a test can prove what never is.
    private sealed class ListLogger : ILogger<OrganizerMailboxService>
    {
        private readonly List<string> _lines = [];

        public string Text => string.Join('\n', _lines);

        public ILogger<OrganizerMailboxService> ForService() => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            _lines.Add(formatter(state, exception) + (exception is null ? string.Empty : exception.ToString()));
    }
}
