using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Authorization;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Application;

/// <summary>
/// The sending and reply settings of an organizer (D-097): what the API accepts, what it never returns, when the verification is lost and what the
/// test of the own SMTP does with the stored password.
/// </summary>
[TestFixture]
public class OrganizerMailSettingsServiceTests
{
    private static readonly DateTime Now = new(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);
    private static readonly string Key = Convert.ToBase64String(Enumerable.Repeat((byte)7, 32).ToArray());
    private static readonly string OtherKey = Convert.ToBase64String(Enumerable.Repeat((byte)9, 32).ToArray());
    private const string Password = "Heslo-pořadatele-1!";

    private readonly Guid _ownerUserId = Guid.NewGuid();
    private Organizer _organizer = null!;
    private FakeSettingsRepository _settings = null!;
    private Mock<IOrganizerRepository> _organizers = null!;
    private Mock<IOwnSmtpTester> _tester = null!;
    private Mock<IExternalMailHostPolicy> _hostPolicy = null!;
    private SecretProtector _secrets = null!;
    private List<OwnSmtpTestRequest> _testRequests = null!;
    private OwnSmtpTestResult _testResult;

    [SetUp]
    public void SetUp()
    {
        _organizer = new Organizer
        {
            Id = Guid.NewGuid(), UserId = _ownerUserId, OrganizationName = "Orlíci Jihlava z. s.", ContactEmail = "info@orlici.example"
        };
        _organizers = new Mock<IOrganizerRepository>();
        _organizers.Setup(r => r.GetByIdAsync(_organizer.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_organizer);

        _settings = new FakeSettingsRepository();
        _secrets = new SecretProtector(Options.Create(new MailSecretsSettings { Key = Key }));

        _hostPolicy = new Mock<IExternalMailHostPolicy>();
        _hostPolicy.Setup(p => p.ValidateAsync(It.IsAny<string>(), It.IsAny<int>(), MailProtocol.Smtp, It.IsAny<CancellationToken>()))
            .ReturnsAsync((string host, int port, MailProtocol _, CancellationToken _) => new ValidatedMailEndpoint(host, port, []));

        _testResult = OwnSmtpTestResult.Passed;
        _testRequests = [];
        _tester = new Mock<IOwnSmtpTester>();
        _tester.Setup(t => t.TestAsync(It.IsAny<OwnSmtpTestRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((OwnSmtpTestRequest request, CancellationToken _) =>
            {
                _testRequests.Add(request);
                return _testResult;
            });
    }

    private OrganizerMailSettingsService CreateService(ISecretProtector? secrets = null, SmtpSettings? instanceSmtp = null, bool demo = false) => new(
        _organizers.Object, _settings, _tester.Object, secrets ?? _secrets, _hostPolicy.Object, Options.Create(instanceSmtp ?? new SmtpSettings()),
        new DemoMode(Options.Create(new DemoSettings { Enabled = demo })), new FakeTimeProvider(new DateTimeOffset(Now)), NullLogger<OrganizerMailSettingsService>.Instance);

    private static ISecretProtector NoKey() => new SecretProtector(Options.Create(new MailSecretsSettings()));

    private static UpdateMailSettingsRequest OwnSmtp(
        string host = "smtp.orlici.example", int port = 587, string? username = "tabor@orlici.example", string? password = Password,
        OwnSmtpSecurity security = OwnSmtpSecurity.StartTls, string? from = "tabor@orlici.example", MailReplyMode replyMode = MailReplyMode.ContactEmail) => new()
    {
        Host = host,
        Port = port,
        Security = security,
        Username = username,
        Password = password,
        OwnFromEmail = from,
        OwnFromName = "Tábor Slunce",
        ReplyMode = replyMode
    };

    private async Task<MailSettingsResponse> SaveAsync(UpdateMailSettingsRequest request, ISecretProtector? secrets = null)
    {
        var (response, error, status) = await CreateService(secrets).UpdateAsync(_organizer.Id, _ownerUserId, false, request);
        Assert.That(status, Is.EqualTo(200), error);
        return response!;
    }

    private async Task VerifyAsync()
    {
        var (response, error, status) = await CreateService().TestSmtpAsync(_organizer.Id, _ownerUserId, false);
        Assert.That(status, Is.EqualTo(200), error);
        Assert.That(response!.Success, Is.True);
    }

    // ==================== GetAsync ====================

    [Test]
    public async Task Get_OrganizerWithoutSettings_GetsTheDefaults_NoOwnServerAndRepliesGoToTheContactEmail()
    {
        var (response, _, status) = await CreateService().GetAsync(_organizer.Id, _ownerUserId, false);

        Assert.That(status, Is.EqualTo(200));
        Assert.Multiple(() =>
        {
            Assert.That(response!.ReplyMode, Is.EqualTo(MailReplyMode.ContactEmail));
            Assert.That(response.Host, Is.Null);
            Assert.That(response.Security, Is.EqualTo(OwnSmtpSecurity.StartTls));
            Assert.That(response.OwnSmtpAvailable, Is.True);
            Assert.That(response.OwnSmtpActive, Is.False);
            Assert.That(response.HasPassword, Is.False);
            Assert.That(response.OwnMailboxAddress, Is.EqualTo("info@orlici.example"));
        });
    }

    [Test]
    public async Task TheNotificationAboutNewMail_IsOnByDefault_StoredWhenSwitched_AndKeptByAFormThatDoesNotKnowTheSwitch()
    {
        var (initial, _, _) = await CreateService().GetAsync(_organizer.Id, _ownerUserId, false);
        Assert.That(initial!.NotifyOnNewMail, Is.True, "an organizer who never saved anything is notified");

        var withoutTheSwitch = await SaveAsync(new UpdateMailSettingsRequest());
        Assert.That(withoutTheSwitch.NotifyOnNewMail, Is.True, "a first save that does not mention it keeps the default");

        var off = await SaveAsync(new UpdateMailSettingsRequest { NotifyOnNewMail = false });
        Assert.Multiple(() =>
        {
            Assert.That(off.NotifyOnNewMail, Is.False);
            Assert.That(_settings.Stored!.NotifyOnNewMail, Is.False);
        });

        var untouched = await SaveAsync(new UpdateMailSettingsRequest { ReplyMode = MailReplyMode.OwnMailbox });
        Assert.That(untouched.NotifyOnNewMail, Is.False, "a form without the field must not switch the notifications back on");

        var on = await SaveAsync(new UpdateMailSettingsRequest { NotifyOnNewMail = true });
        Assert.That(on.NotifyOnNewMail, Is.True);
    }

    [Test]
    public async Task TheNoticeAboutChangesOfApplications_IsADailyDigestByDefault_StoredWhenChosen_AndKeptByAFormThatDoesNotKnowIt()
    {
        var (initial, _, _) = await CreateService().GetAsync(_organizer.Id, _ownerUserId, false);
        Assert.That(initial!.ChangeNotification, Is.EqualTo(ChangeNotificationMode.Digest), "an organizer who never saved anything gets the digest (D-144)");

        var withoutTheChoice = await SaveAsync(new UpdateMailSettingsRequest());
        Assert.That(withoutTheChoice.ChangeNotification, Is.EqualTo(ChangeNotificationMode.Digest), "a first save that does not mention it keeps the default");

        var immediate = await SaveAsync(new UpdateMailSettingsRequest { ChangeNotification = ChangeNotificationMode.Immediate });
        Assert.Multiple(() =>
        {
            Assert.That(immediate.ChangeNotification, Is.EqualTo(ChangeNotificationMode.Immediate));
            Assert.That(_settings.Stored!.ChangeNotification, Is.EqualTo(ChangeNotificationMode.Immediate));
        });

        var untouched = await SaveAsync(new UpdateMailSettingsRequest { ReplyMode = MailReplyMode.OwnMailbox });
        Assert.That(untouched.ChangeNotification, Is.EqualTo(ChangeNotificationMode.Immediate), "a form without the field must not reset the choice");

        var off = await SaveAsync(new UpdateMailSettingsRequest { ChangeNotification = ChangeNotificationMode.Off });
        Assert.That(off.ChangeNotification, Is.EqualTo(ChangeNotificationMode.Off));
    }

    [Test]
    public async Task AnUnknownChoiceOfTheNoticeAboutChanges_IsRefused_AndNothingIsStored()
    {
        var (response, error, status) = await CreateService().UpdateAsync(
            _organizer.Id, _ownerUserId, false, new UpdateMailSettingsRequest { ChangeNotification = (ChangeNotificationMode)99 });

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(400));
            Assert.That(response, Is.Null);
            Assert.That(error, Is.Not.Null);
            Assert.That(_settings.Stored, Is.Null);
        });
    }

    [Test]
    public async Task TheFirstSave_ThatMeetsTheRowTheNotificationClaimJustCreated_IsAppliedToThatRow()
    {
        // E3a review: the claim of the notification inserts the row of an organizer who never saved anything, between the read of the service that
        // found none and its save; the unique index of the organizer refused the save and the organizer got a 500.
        _settings.ClaimWinsTheNextInsert = true;

        var response = await SaveAsync(OwnSmtp(replyMode: MailReplyMode.OwnMailbox));

        Assert.Multiple(() =>
        {
            Assert.That(_settings.InsertAttempts, Is.EqualTo(1), "the second pass updates the row, it does not insert");
            Assert.That(response.Host, Is.EqualTo("smtp.orlici.example"));
            Assert.That(response.ReplyMode, Is.EqualTo(MailReplyMode.OwnMailbox));
            Assert.That(_settings.Stored!.Host, Is.EqualTo("smtp.orlici.example"));
            Assert.That(_settings.Stored.PasswordCipher, Is.Not.Null);
            Assert.That(_settings.Stored.LastNewMailNotifiedAt, Is.EqualTo(Now), "the claim of the notification stays on the row");
            Assert.That(_settings.Stored.NotifyOnNewMail, Is.True, "a first save that does not mention the switch keeps the default");
        });
    }

    [Test]
    public async Task TheFirstSave_ThatKeepsMeetingARowThatIsNotThere_IsAnswered409_AfterOneRetry()
    {
        _settings.RefuseEveryInsert = true;

        var (response, error, status) = await CreateService().UpdateAsync(_organizer.Id, _ownerUserId, false, new UpdateMailSettingsRequest());

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(status, Is.EqualTo(409));
            Assert.That(error, Is.EqualTo(OrganizerMailSettingsService.SavedMeanwhileError));
            Assert.That(_settings.InsertAttempts, Is.EqualTo(2), "once more, not without end");
        });
    }

    // ---- the mail is not set up (no own server in use, none on the instance): the e-mails wait and the organizer is told ----

    private static SmtpSettings InstanceSmtp() => new() { Enabled = true, Host = "smtp.instance.example" };

    [Test]
    public async Task Get_WithoutAnyServer_SaysTheMailIsNotSetUp_AndCountsTheEmailsThatWait()
    {
        _settings.WaitingEmails = 4;

        var (response, _, _) = await CreateService().GetAsync(_organizer.Id, _ownerUserId, false);

        Assert.Multiple(() =>
        {
            Assert.That(response!.MailNotConfigured, Is.True);
            Assert.That(response.WaitingEmailCount, Is.EqualTo(4));
        });
    }

    [Test]
    public async Task Get_WhenTheInstanceHasAServer_TheMailIsSetUp_AndNothingIsCounted()
    {
        _settings.WaitingEmails = 4;

        var (response, _, _) = await CreateService(instanceSmtp: InstanceSmtp()).GetAsync(_organizer.Id, _ownerUserId, false);

        Assert.Multiple(() =>
        {
            Assert.That(response!.MailNotConfigured, Is.False);
            Assert.That(response.WaitingEmailCount, Is.Zero, "nothing waits for the setup of an instance that has a server");
        });
    }

    // Phase 6: the public demo sends nothing and keeps every e-mail for its page of the sent mail, so its mail is set up and nothing waits, without any server.
    [Test]
    public async Task Get_OnThePublicDemo_TheMailIsSetUp_WithoutAnyServer_AndNothingIsCounted()
    {
        _settings.WaitingEmails = 4;

        var (response, _, _) = await CreateService(demo: true).GetAsync(_organizer.Id, _ownerUserId, false);

        Assert.Multiple(() =>
        {
            Assert.That(response!.MailNotConfigured, Is.False);
            Assert.That(response.WaitingEmailCount, Is.Zero);
        });
    }

    [Test]
    public async Task Get_AVerifiedOwnServerSetsTheMailUp_EvenWhenTheInstanceHasNone()
    {
        _settings.Stored = new OrganizerMailSettings
        {
            OrganizerId = _organizer.Id, Host = "smtp.orlici.example", Port = 587, OwnFromEmail = "tabor@orlici.example",
            VerifiedAt = Now
        };

        var (response, _, _) = await CreateService().GetAsync(_organizer.Id, _ownerUserId, false);

        Assert.Multiple(() =>
        {
            Assert.That(response!.OwnSmtpActive, Is.True);
            Assert.That(response.MailNotConfigured, Is.False);
        });
    }

    [Test]
    public async Task Get_AnOwnServerThatIsSavedButNotVerified_DoesNotSetTheMailUp()
    {
        _settings.Stored = new OrganizerMailSettings
        {
            OrganizerId = _organizer.Id, Host = "smtp.orlici.example", Port = 587, OwnFromEmail = "tabor@orlici.example"
        };

        var (response, _, _) = await CreateService().GetAsync(_organizer.Id, _ownerUserId, false);

        Assert.Multiple(() =>
        {
            Assert.That(response!.OwnSmtpActive, Is.False);
            Assert.That(response.MailNotConfigured, Is.True);
        });
    }

    [Test]
    public async Task Get_AnOwnServerWithoutTheKey_DoesNotSetTheMailUp()
    {
        _settings.Stored = new OrganizerMailSettings
        {
            OrganizerId = _organizer.Id, Host = "smtp.orlici.example", Port = 587, OwnFromEmail = "tabor@orlici.example",
            VerifiedAt = Now
        };

        var (response, _, _) = await CreateService(NoKey()).GetAsync(_organizer.Id, _ownerUserId, false);

        Assert.That(response!.MailNotConfigured, Is.True);
    }

    [Test]
    public async Task Get_WithoutTheKey_SaysTheOwnSmtpIsUnavailable()
    {
        var (response, _, _) = await CreateService(NoKey()).GetAsync(_organizer.Id, _ownerUserId, false);

        Assert.That(response!.OwnSmtpAvailable, Is.False);
    }

    [Test]
    public async Task Get_NeverReturnsThePassword_OnlyThatOneIsStored()
    {
        await SaveAsync(OwnSmtp());

        var (response, _, _) = await CreateService().GetAsync(_organizer.Id, _ownerUserId, false);

        Assert.That(response!.HasPassword, Is.True);
        Assert.That(System.Text.Json.JsonSerializer.Serialize(response), Does.Not.Contain(Password).And.Not.Contain("v1."));
    }

    [Test]
    public async Task Get_TheAdminReads_AStrangerIsRefused_AMissingOrganizerIsNotFound()
    {
        var service = CreateService();

        var admin = await service.GetAsync(_organizer.Id, Guid.NewGuid(), true);
        var stranger = await service.GetAsync(_organizer.Id, Guid.NewGuid(), false);
        var missing = await service.GetAsync(Guid.NewGuid(), _ownerUserId, false);

        Assert.Multiple(() =>
        {
            Assert.That(admin.StatusCode, Is.EqualTo(200));
            Assert.That(stranger.StatusCode, Is.EqualTo(403));
            Assert.That(missing.StatusCode, Is.EqualTo(404));
        });
    }

    // ==================== UpdateAsync: who and what ====================

    [Test]
    public async Task Update_TheAdminCannotWrite_AndAStrangerIsRefused()
    {
        var service = CreateService();

        var admin = await service.UpdateAsync(_organizer.Id, Guid.NewGuid(), true, OwnSmtp());
        var stranger = await service.UpdateAsync(_organizer.Id, Guid.NewGuid(), false, OwnSmtp());

        Assert.Multiple(() =>
        {
            Assert.That(admin.StatusCode, Is.EqualTo(403));
            Assert.That(admin.Error, Is.EqualTo(ResourceAccess.AdminCannotAct));
            Assert.That(stranger.StatusCode, Is.EqualTo(403));
            Assert.That(_settings.Stored, Is.Null);
        });
    }

    [Test]
    public async Task Update_OwnSmtp_StoresTheEncryptedPassword_AndTheResponseHasNone()
    {
        var response = await SaveAsync(OwnSmtp());

        Assert.Multiple(() =>
        {
            Assert.That(_settings.Stored!.PasswordCipher, Is.Not.Null.And.Not.Contain(Password));
            Assert.That(_secrets.Decrypt(_settings.Stored.PasswordCipher!), Is.EqualTo(Password));
            Assert.That(response.HasPassword, Is.True);
            Assert.That(response.VerifiedAt, Is.Null, "a saved server is not used before a test passed");
            Assert.That(response.OwnSmtpActive, Is.False);
            Assert.That(_settings.Stored.Host, Is.EqualTo("smtp.orlici.example"));
        });
    }

    [Test]
    public async Task Update_HostIsLowerCasedAndTrimmed()
    {
        await SaveAsync(OwnSmtp(host: "  SMTP.Orlici.Example "));

        Assert.That(_settings.Stored!.Host, Is.EqualTo("smtp.orlici.example"));
    }

    [Test]
    public async Task Update_WithoutTheKey_OwnSmtpIsRefusedWith409_ButTheRepliesStillSave()
    {
        var service = CreateService(NoKey());

        var own = await service.UpdateAsync(_organizer.Id, _ownerUserId, false, OwnSmtp());
        var replies = await service.UpdateAsync(_organizer.Id, _ownerUserId, false,
            new UpdateMailSettingsRequest { ReplyMode = MailReplyMode.OwnMailbox });

        Assert.Multiple(() =>
        {
            Assert.That(own.StatusCode, Is.EqualTo(409));
            Assert.That(own.Error, Is.EqualTo(OrganizerMailSettingsService.UnavailableError));
            Assert.That(replies.StatusCode, Is.EqualTo(200));
            Assert.That(_settings.Stored!.ReplyMode, Is.EqualTo(MailReplyMode.OwnMailbox));
            Assert.That(_settings.Stored.Host, Is.Null);
        });
    }

    // The key is gone after the server was saved (a new instance, a lost secret): the rest of the settings still saves while the server stays as it is.
    [Test]
    public async Task Update_WithoutTheKey_AnUnchangedServerStaysAsItIs_WhileTheRepliesAndTheNoticesSave()
    {
        await SaveAsync(OwnSmtp());
        var cipher = _settings.Stored!.PasswordCipher;
        var request = OwnSmtp(password: "", replyMode: MailReplyMode.OwnMailbox);
        request.NotifyOnNewMail = false;

        var (response, error, status) = await CreateService(NoKey()).UpdateAsync(_organizer.Id, _ownerUserId, false, request);

        Assert.That(status, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.OwnSmtpAvailable, Is.False);
            Assert.That(response.Host, Is.EqualTo("smtp.orlici.example"));
            Assert.That(_settings.Stored!.PasswordCipher, Is.EqualTo(cipher));
            Assert.That(_settings.Stored.ReplyMode, Is.EqualTo(MailReplyMode.OwnMailbox));
            Assert.That(_settings.Stored.NotifyOnNewMail, Is.False);
        });
    }

    [Test]
    public async Task Update_WithoutTheKey_AChangedServerOrANewPassword_Is409_AndNothingIsApplied()
    {
        await SaveAsync(OwnSmtp());
        var service = CreateService(NoKey());

        var otherHost = await service.UpdateAsync(_organizer.Id, _ownerUserId, false, OwnSmtp(host: "smtp.other.example"));
        var newPassword = await service.UpdateAsync(_organizer.Id, _ownerUserId, false, OwnSmtp(password: "Nove-heslo-2!"));

        Assert.Multiple(() =>
        {
            Assert.That(otherHost.StatusCode, Is.EqualTo(409));
            Assert.That(newPassword.StatusCode, Is.EqualTo(409));
            Assert.That(newPassword.Error, Is.EqualTo(OrganizerMailSettingsService.UnavailableError));
            Assert.That(_settings.Stored!.Host, Is.EqualTo("smtp.orlici.example"));
        });
    }

    // Without a host there is no own server, so a password sent along has nowhere to go: it is dropped, and the missing key is no reason to refuse.
    [Test]
    public async Task Update_APasswordWithoutAHost_IsDropped_AndNeedsNoKey()
    {
        var request = OwnSmtp();
        request.Host = "";

        var (response, error, status) = await CreateService(NoKey()).UpdateAsync(_organizer.Id, _ownerUserId, false, request);

        Assert.That(status, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.HasPassword, Is.False);
            Assert.That(_settings.Stored!.PasswordCipher, Is.Null);
            Assert.That(_settings.Stored.Host, Is.Null);
            Assert.That(_settings.Stored.Port, Is.Null);
            Assert.That(_settings.Stored.Username, Is.Null);
        });
    }

    [TestCase("smtp.orlici.example", null, "tabor@orlici.example", TestName = "Update_OwnSmtpWithoutAPort_Is400")]
    [TestCase("smtp.orlici.example", 587, null, TestName = "Update_OwnSmtpWithoutASenderAddress_Is400")]
    [TestCase("smtp.orlici.example", 587, "not-an-address", TestName = "Update_OwnSmtpWithAnInvalidSenderAddress_Is400")]
    [TestCase("smtp.orlici.example/evil", 587, "tabor@orlici.example", TestName = "Update_HostWithAPath_Is400")]
    [TestCase("smtp.orlici.example\r\nX: y", 587, "tabor@orlici.example", TestName = "Update_HostWithControlCharacters_Is400")]
    public async Task Update_InvalidOwnSmtp_Is400_AndNothingIsStored(string? host, int? port, string? from)
    {
        var request = OwnSmtp(from: from);
        request.Host = host;
        request.Port = port;

        var (_, _, status) = await CreateService().UpdateAsync(_organizer.Id, _ownerUserId, false, request);

        Assert.That(status, Is.EqualTo(400));
        Assert.That(_settings.Stored, Is.Null);
    }

    [Test]
    public async Task Update_AHostTheGuardRefuses_Is400WithTheCzechReason_NeverTheAddress()
    {
        _hostPolicy.Setup(p => p.ValidateAsync("db.internal.example", 587, MailProtocol.Smtp, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new MailHostNotAllowedException(MailHostRejection.AddressNotAllowed));

        var (_, error, status) = await CreateService().UpdateAsync(_organizer.Id, _ownerUserId, false, OwnSmtp(host: "db.internal.example"));

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(MailHostRejectionTexts.For(MailHostRejection.AddressNotAllowed)));
        Assert.That(_settings.Stored, Is.Null);
    }

    [Test]
    public async Task Update_WithoutAHost_DoesNotAskTheGuard_AndTheServerFieldsAreOptional()
    {
        await SaveAsync(new UpdateMailSettingsRequest { ReplyMode = MailReplyMode.OwnMailbox });

        _hostPolicy.VerifyNoOtherCalls();
        Assert.Multiple(() =>
        {
            Assert.That(_settings.Stored!.Host, Is.Null);
            Assert.That(_settings.Stored.ReplyMode, Is.EqualTo(MailReplyMode.OwnMailbox));
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public async Task Update_ABlankHost_IsNoOwnServer(string? host)
    {
        var request = OwnSmtp();
        request.Host = host;
        request.Port = null;
        request.OwnFromEmail = null;

        var response = await SaveAsync(request);

        Assert.Multiple(() =>
        {
            Assert.That(response.Host, Is.Null);
            Assert.That(response.OwnSmtpActive, Is.False);
            _hostPolicy.VerifyNoOtherCalls();
        });
    }

    [Test]
    public async Task Update_LoginWithoutAPasswordForANewServer_Is400()
    {
        var (_, error, status) = await CreateService().UpdateAsync(_organizer.Id, _ownerUserId, false, OwnSmtp(password: null));

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(OrganizerMailSettingsService.PasswordRequiredError));
    }

    [Test]
    public async Task Update_AServerWithoutALogin_KeepsNoPassword()
    {
        await SaveAsync(OwnSmtp());

        await SaveAsync(OwnSmtp(username: null, password: null));

        Assert.That(_settings.Stored!.PasswordCipher, Is.Null);
        Assert.That(_settings.Stored.Username, Is.Null);
    }

    // ==================== UpdateAsync: the password and the verification ====================

    [Test]
    public async Task Update_AnEmptyPasswordKeepsTheStoredOne_WhenTheConnectionIsTheSame()
    {
        await SaveAsync(OwnSmtp());
        var cipher = _settings.Stored!.PasswordCipher;

        await SaveAsync(OwnSmtp(password: ""));

        Assert.That(_settings.Stored.PasswordCipher, Is.EqualTo(cipher));
    }

    [TestCase("host", TestName = "Update_ChangedHostAsksForThePasswordAgain")]
    [TestCase("port", TestName = "Update_ChangedPortAsksForThePasswordAgain")]
    [TestCase("security", TestName = "Update_ChangedSecurityAsksForThePasswordAgain")]
    [TestCase("username", TestName = "Update_ChangedUsernameAsksForThePasswordAgain")]
    public async Task Update_ChangedConnectionWithoutAPassword_Is400_AndTheStoredPasswordStaysWhereItWas(string changed)
    {
        await SaveAsync(OwnSmtp());
        var before = _settings.Stored!.PasswordCipher;
        var request = OwnSmtp(password: null);
        switch (changed)
        {
            case "host": request.Host = "smtp.evil.example"; break;
            case "port": request.Port = 465; break;
            case "security": request.Security = OwnSmtpSecurity.SslOnConnect; break;
            default: request.Username = "someone-else@orlici.example"; break;
        }

        var (_, error, status) = await CreateService().UpdateAsync(_organizer.Id, _ownerUserId, false, request);

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(OrganizerMailSettingsService.PasswordAgainError));
        Assert.That(_settings.Stored.PasswordCipher, Is.EqualTo(before));
        Assert.That(_settings.Stored.Host, Is.EqualTo("smtp.orlici.example"), "nothing of the refused request is applied");
    }

    [Test]
    public async Task Update_ChangedConnectionWithAPassword_ClearsTheVerificationAndTheFailure()
    {
        await SaveAsync(OwnSmtp());
        await VerifyAsync();
        _settings.Stored!.LastFailureAt = Now;
        _settings.Stored.LastFailureCategory = "Timeout";

        var response = await SaveAsync(OwnSmtp(host: "smtp2.orlici.example"));

        Assert.Multiple(() =>
        {
            Assert.That(response.VerifiedAt, Is.Null);
            Assert.That(response.LastFailureAt, Is.Null);
            Assert.That(response.LastFailureCategory, Is.Null);
        });
    }

    [Test]
    public async Task Update_ANewPasswordOnly_ClearsTheVerification()
    {
        await SaveAsync(OwnSmtp());
        await VerifyAsync();

        var response = await SaveAsync(OwnSmtp(password: "Nove-heslo-2!"));

        Assert.That(response.VerifiedAt, Is.Null);
        Assert.That(_secrets.Decrypt(_settings.Stored!.PasswordCipher!), Is.EqualTo("Nove-heslo-2!"));
    }

    [Test]
    public async Task Update_ANewSenderAddress_ClearsTheVerification()
    {
        await SaveAsync(OwnSmtp());
        await VerifyAsync();

        var response = await SaveAsync(OwnSmtp(password: "", from: "jiny@orlici.example"));

        Assert.That(response.VerifiedAt, Is.Null);
    }

    [Test]
    public async Task Update_OnlyTheRepliesOrTheSenderNameChange_KeepTheVerification()
    {
        await SaveAsync(OwnSmtp());
        await VerifyAsync();

        var request = OwnSmtp(password: "", replyMode: MailReplyMode.OwnMailbox);
        request.OwnFromName = "Jiné jméno";
        var response = await SaveAsync(request);

        Assert.That(response.VerifiedAt, Is.EqualTo(Now));
        Assert.That(response.OwnSmtpActive, Is.True);
    }

    // Emptying the host takes the own server away: what belongs to the server goes (port, login, password, the verification), the sender address and
    // the choice of the replies stay, because the replies of the own mailbox go to that address.
    [Test]
    public async Task Update_EmptyingTheHost_DropsTheServer_ButKeepsTheSenderAddressAndTheReplies()
    {
        await SaveAsync(OwnSmtp(replyMode: MailReplyMode.OwnMailbox));
        await VerifyAsync();
        _settings.Stored!.LastFailureAt = Now;
        _settings.Stored.LastFailureCategory = "Timeout";

        var response = await SaveAsync(new UpdateMailSettingsRequest
        {
            Host = "",
            Port = 587,
            Security = OwnSmtpSecurity.StartTls,
            Username = "tabor@orlici.example",
            Password = Password,
            OwnFromEmail = "tabor@orlici.example",
            ReplyMode = MailReplyMode.OwnMailbox
        });

        Assert.Multiple(() =>
        {
            Assert.That(response.OwnSmtpActive, Is.False);
            Assert.That(response.HasPassword, Is.False);
            Assert.That(response.VerifiedAt, Is.Null);
            Assert.That(response.LastFailureAt, Is.Null);
            Assert.That(response.Host, Is.Null);
            Assert.That(response.Port, Is.Null);
            Assert.That(response.Username, Is.Null);
            Assert.That(_settings.Stored!.PasswordCipher, Is.Null);
            Assert.That(response.OwnFromEmail, Is.EqualTo("tabor@orlici.example"));
            Assert.That(response.ReplyMode, Is.EqualTo(MailReplyMode.OwnMailbox));
            Assert.That(response.OwnMailboxAddress, Is.EqualTo("tabor@orlici.example"));
        });
    }

    [Test]
    public async Task Update_TheServerComesBackAfterItWasDropped_AsANewServerThatAsksForThePassword()
    {
        await SaveAsync(OwnSmtp());
        await SaveAsync(new UpdateMailSettingsRequest { OwnFromEmail = "tabor@orlici.example" });

        var (_, error, status) = await CreateService().UpdateAsync(_organizer.Id, _ownerUserId, false, OwnSmtp(password: null));

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(OrganizerMailSettingsService.PasswordRequiredError));
    }

    [Test]
    public async Task Update_OwnMailboxReplies_AreSentToTheSenderAddressOfTheOwnServer_OrTheContactEmail()
    {
        var withFrom = await SaveAsync(OwnSmtp(replyMode: MailReplyMode.OwnMailbox));
        var withoutFrom = await SaveAsync(new UpdateMailSettingsRequest { ReplyMode = MailReplyMode.OwnMailbox });

        Assert.That(withFrom.OwnMailboxAddress, Is.EqualTo("tabor@orlici.example"));
        Assert.That(withoutFrom.OwnMailboxAddress, Is.EqualTo("info@orlici.example"));
    }

    // ==================== TestSmtpAsync ====================

    [Test]
    public async Task Test_Success_SendsTheTestEmailToTheContactEmail_WithTheDecryptedPassword_AndVerifies()
    {
        await SaveAsync(OwnSmtp());

        var (response, _, status) = await CreateService().TestSmtpAsync(_organizer.Id, _ownerUserId, false);

        Assert.That(status, Is.EqualTo(200));
        Assert.Multiple(() =>
        {
            Assert.That(response!.Success, Is.True);
            Assert.That(response.VerifiedAt, Is.EqualTo(Now));
            Assert.That(_settings.Stored!.VerifiedAt, Is.EqualTo(Now));
            Assert.That(_testRequests, Has.Count.EqualTo(1));
            Assert.That(_testRequests[0].Recipient, Is.EqualTo("info@orlici.example"));
            Assert.That(_testRequests[0].Password, Is.EqualTo(Password));
            Assert.That(_testRequests[0].Host, Is.EqualTo("smtp.orlici.example"));
            Assert.That(_testRequests[0].FromEmail, Is.EqualTo("tabor@orlici.example"));
        });
    }

    [Test]
    public async Task Test_Failure_Is200WithTheCategory_RemembersItAndDoesNotVerify()
    {
        await SaveAsync(OwnSmtp());
        _testResult = OwnSmtpTestResult.Failed(EmailEventCategories.AuthenticationFailed);

        var (response, error, status) = await CreateService().TestSmtpAsync(_organizer.Id, _ownerUserId, false);

        Assert.That(status, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.Success, Is.False);
            Assert.That(response.Category, Is.EqualTo(EmailEventCategories.AuthenticationFailed));
            Assert.That(_settings.Stored!.VerifiedAt, Is.Null);
            Assert.That(_settings.Stored.LastFailureCategory, Is.EqualTo(EmailEventCategories.AuthenticationFailed));
            Assert.That(_settings.Stored.LastFailureAt, Is.EqualTo(Now));
        });
    }

    [Test]
    public async Task Test_ASuccessClearsTheEarlierFailure()
    {
        await SaveAsync(OwnSmtp());
        _testResult = OwnSmtpTestResult.Failed(EmailEventCategories.Timeout);
        await CreateService().TestSmtpAsync(_organizer.Id, _ownerUserId, false);
        _testResult = OwnSmtpTestResult.Passed;

        await CreateService().TestSmtpAsync(_organizer.Id, _ownerUserId, false);

        Assert.That(_settings.Stored!.LastFailureAt, Is.Null);
        Assert.That(_settings.Stored.LastFailureCategory, Is.Null);
    }

    [Test]
    public async Task Test_ADetailsChangeDuringTheTest_IsNotVerified()
    {
        await SaveAsync(OwnSmtp());
        _tester.Setup(t => t.TestAsync(It.IsAny<OwnSmtpTestRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                // The organizer saves another server while the test runs.
                _settings.Stored!.Host = "smtp.other.example";
                return OwnSmtpTestResult.Passed;
            });

        var (_, error, status) = await CreateService().TestSmtpAsync(_organizer.Id, _ownerUserId, false);

        Assert.That(status, Is.EqualTo(409));
        Assert.That(error, Is.EqualTo(OrganizerMailSettingsService.ChangedMeanwhileError));
        Assert.That(_settings.Stored!.VerifiedAt, Is.Null);
    }

    [Test]
    public async Task Test_WithoutTheKeyOrWithoutSettings_Is409_AndNothingIsTried()
    {
        var withoutSettings = await CreateService().TestSmtpAsync(_organizer.Id, _ownerUserId, false);
        await SaveAsync(OwnSmtp());
        var withoutKey = await CreateService(NoKey()).TestSmtpAsync(_organizer.Id, _ownerUserId, false);

        Assert.Multiple(() =>
        {
            Assert.That(withoutSettings.StatusCode, Is.EqualTo(409));
            Assert.That(withoutSettings.Error, Is.EqualTo(OrganizerMailSettingsService.NothingToTestError));
            Assert.That(withoutKey.StatusCode, Is.EqualTo(409));
            Assert.That(withoutKey.Error, Is.EqualTo(OrganizerMailSettingsService.UnavailableError));
            Assert.That(_testRequests, Is.Empty);
        });
    }

    [Test]
    public async Task Test_APasswordTheKeyCannotReadAnyMore_Is409AskingForItAgain_AndNothingIsTried()
    {
        await SaveAsync(OwnSmtp(), new SecretProtector(Options.Create(new MailSecretsSettings { Key = OtherKey })));

        var (_, error, status) = await CreateService().TestSmtpAsync(_organizer.Id, _ownerUserId, false);

        Assert.That(status, Is.EqualTo(409));
        Assert.That(error, Is.EqualTo(OrganizerMailSettingsService.PasswordUnreadableError));
        Assert.That(_testRequests, Is.Empty);
    }

    [Test]
    public async Task Test_TheAdminAndAStrangerAreRefused_AndNothingIsTried()
    {
        await SaveAsync(OwnSmtp());
        var service = CreateService();

        var admin = await service.TestSmtpAsync(_organizer.Id, Guid.NewGuid(), true);
        var stranger = await service.TestSmtpAsync(_organizer.Id, Guid.NewGuid(), false);

        Assert.Multiple(() =>
        {
            Assert.That(admin.StatusCode, Is.EqualTo(403));
            Assert.That(admin.Error, Is.EqualTo(ResourceAccess.AdminCannotAct));
            Assert.That(stranger.StatusCode, Is.EqualTo(403));
            Assert.That(_testRequests, Is.Empty);
        });
    }

    [Test]
    public void TheRequestOfTheTestDoesNotPrintThePassword()
    {
        var request = new OwnSmtpTestRequest
        {
            Host = "h.example", Port = 587, Security = OwnSmtpSecurity.StartTls, Username = "u", Password = Password,
            FromEmail = "a@b.example", Recipient = "c@d.example"
        };

        Assert.That(request.ToString(), Does.Not.Contain(Password));
    }

    /// <summary>One organizer's row in memory, with the conditional updates of the repository (verification only while the details are the tested ones).</summary>
    private sealed class FakeSettingsRepository : IOrganizerMailSettingsRepository
    {
        public OrganizerMailSettings? Stored { get; set; }

        public Task<OrganizerMailSettings?> GetByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Stored);

        public Task<OrganizerMailSettings?> GetReadOnlyByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Stored);

        /// <summary>How many times the service tried to add the first row of the organizer.</summary>
        public int InsertAttempts { get; private set; }

        /// <summary>
        /// The next insert meets the row that the claim of the notification about new mail created between the read of the service and its save (the
        /// unique index of the organizer refuses the insert): the row is in the repository afterwards, as the claim writes it.
        /// </summary>
        public bool ClaimWinsTheNextInsert { get; set; }

        /// <summary>Every insert is refused and no row appears (a row that is gone again before the service reads it).</summary>
        public bool RefuseEveryInsert { get; set; }

        public Task<bool> TryAddAsync(OrganizerMailSettings settings, CancellationToken cancellationToken = default)
        {
            InsertAttempts++;
            if (RefuseEveryInsert)
            {
                return Task.FromResult(false);
            }

            if (ClaimWinsTheNextInsert)
            {
                ClaimWinsTheNextInsert = false;
                Stored = new OrganizerMailSettings { Id = Guid.NewGuid(), OrganizerId = settings.OrganizerId, LastNewMailNotifiedAt = Now, UpdatedAt = Now };
                return Task.FromResult(false);
            }

            Stored = settings;
            return Task.FromResult(true);
        }

        public Task SaveChangesAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        /// <summary>What <see cref="CountEmailsAwaitingSetupAsync"/> answers (the real count is tested against PostgreSQL).</summary>
        public int WaitingEmails { get; set; }

        public Task<int> CountEmailsAwaitingSetupAsync(Guid organizerId, CancellationToken cancellationToken = default) =>
            Task.FromResult(WaitingEmails);

        public Task<bool> MarkVerifiedAsync(Guid organizerId, OwnSmtpConnection tested, DateTime verifiedAt, CancellationToken cancellationToken = default)
        {
            if (!Matches(tested))
            {
                return Task.FromResult(false);
            }

            Stored!.VerifiedAt = verifiedAt;
            Stored.LastFailureAt = null;
            Stored.LastFailureCategory = null;
            return Task.FromResult(true);
        }

        public Task<bool> RecordTestFailureAsync(
            Guid organizerId, OwnSmtpConnection tested, string category, DateTime failedAt, CancellationToken cancellationToken = default)
        {
            if (!Matches(tested))
            {
                return Task.FromResult(false);
            }

            Stored!.LastFailureAt = failedAt;
            Stored.LastFailureCategory = category;
            return Task.FromResult(true);
        }

        // The claim of the notification about new mail is not what the settings service does; InMemoryMailSettingsRepository has it.
        public Task<bool> TryClaimNewMailNotificationAsync(
            Guid organizerId, DateTime now, TimeSpan minInterval, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task ReleaseNewMailNotificationAsync(Guid organizerId, DateTime claimedAt, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        private bool Matches(OwnSmtpConnection tested) =>
            Stored is { } s && s.Host == tested.Host && s.Port == tested.Port && s.Security == tested.Security && s.Username == tested.Username
            && s.PasswordCipher == tested.PasswordCipher && s.OwnFromEmail == tested.FromEmail;
    }
}
