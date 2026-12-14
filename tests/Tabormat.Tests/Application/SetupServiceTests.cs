using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

/// <summary>
/// The first-run setup (<see cref="SetupService"/>): what it checks and in which order, that nothing is stored or sent before the token is right, what a
/// failed SMTP leaves behind (nothing), what the right code creates and that a setup that is closed stays closed. The real transaction, the lock and the
/// concurrency are the business of <c>FirstRunSetupTests</c> of the integration tests, which run against PostgreSQL.
/// </summary>
[TestFixture]
public class SetupServiceTests
{
    private const string Token = "token-z-prostredi-0123456789";
    private const string OwnerEmail = "majitel@example.test";
    private const string SmtpPassword = "Heslo-k-serveru-1!";
    private static readonly string Key = Convert.ToBase64String(Enumerable.Repeat((byte)7, 32).ToArray());
    private static readonly DateTime Now = new(2026, 12, 10, 10, 0, 0, DateTimeKind.Utc);

    private Mock<IOrganizerRepository> _organizers = null!;
    private Mock<IOrganizerBillingRepository> _billing = null!;
    private Mock<IOrganizerMailSettingsRepository> _mailSettings = null!;
    private Mock<IUserRepository> _users = null!;
    private Mock<IAuthService> _auth = null!;
    private Mock<IPasswordHasher> _hasher = null!;
    private Mock<IExternalMailHostPolicy> _hostPolicy = null!;
    private Mock<IOwnSmtpTester> _tester = null!;
    private SecretProtector _secrets = null!;
    private SetupTokenStore _token = null!;
    private SetupPendingStore _pending = null!;
    private FakeTimeProvider _time = null!;
    private List<OwnSmtpTestRequest> _sent = null!;
    private OwnSmtpTestResult _testResult;
    private int _organizerCount;
    private bool _allowMultipleOrganizers;
    private string _dataFolder = null!;

    [SetUp]
    public void SetUp()
    {
        _dataFolder = Path.Combine(Path.GetTempPath(), $"tabormat-setup-service-{Guid.NewGuid():N}");
        _organizerCount = 0;
        _allowMultipleOrganizers = false;
        _organizers = new Mock<IOrganizerRepository>();
        _organizers.Setup(r => r.CountAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => _organizerCount);
        _billing = new Mock<IOrganizerBillingRepository>();
        _mailSettings = new Mock<IOrganizerMailSettingsRepository>();
        _mailSettings.Setup(r => r.TryAddAsync(It.IsAny<OrganizerMailSettings>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _users = new Mock<IUserRepository>();
        _auth = new Mock<IAuthService>();
        _auth.Setup(a => a.StartSessionAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((User user, CancellationToken _) => new LoginResponse { Token = "jwt", UserId = user.Id, Email = user.Email, Role = user.Role });
        _hasher = new Mock<IPasswordHasher>();
        _hasher.Setup(h => h.ValidatePasswordRequirements(It.IsAny<string>())).Returns<string>(p => p.Length >= 8);
        _hasher.Setup(h => h.HashPassword(It.IsAny<string>())).Returns<string>(p => $"hashed:{p}");
        _hostPolicy = new Mock<IExternalMailHostPolicy>();
        _hostPolicy.Setup(p => p.ValidateAsync(It.IsAny<string>(), It.IsAny<int>(), MailProtocol.Smtp, It.IsAny<CancellationToken>()))
            .ReturnsAsync((string host, int port, MailProtocol _, CancellationToken _) => new ValidatedMailEndpoint(host, port, []));
        _sent = [];
        _testResult = OwnSmtpTestResult.Passed;
        _tester = new Mock<IOwnSmtpTester>();
        _tester.Setup(t => t.TestAsync(It.IsAny<OwnSmtpTestRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((OwnSmtpTestRequest request, CancellationToken _) =>
            {
                _sent.Add(request);
                return _testResult;
            });
        _secrets = new SecretProtector(Options.Create(new MailSecretsSettings { Key = Key }));
        _token = NewToken();
        _pending = new SetupPendingStore();
        _time = new FakeTimeProvider(new DateTimeOffset(Now));
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_dataFolder))
        {
            Directory.Delete(_dataFolder, recursive: true);
        }
    }

    private SetupTokenStore NewToken()
    {
        var store = new SetupTokenStore(
            Options.Create(new SetupSettings { Token = Token }),
            Options.Create(new InstanceSettings { DataPath = _dataFolder }),
            new HostingEnvironment { EnvironmentName = "Production", ContentRootPath = Path.GetTempPath() },
            NullLogger<SetupTokenStore>.Instance);
        store.Initialize(setupOpen: true);
        return store;
    }

    private SetupService Service(ISecretProtector? secrets = null) => new(
        _organizers.Object, _billing.Object, _mailSettings.Object, _users.Object, _auth.Object, _hasher.Object,
        secrets ?? _secrets, _hostPolicy.Object, _tester.Object, _token, _pending, new PassThroughUnitOfWork(),
        Options.Create(new InstanceSettings { AllowMultipleOrganizers = _allowMultipleOrganizers }),
        _time, NullLogger<SetupService>.Instance);

    private static SetupSendCodeRequest Wizard(Action<SetupSendCodeRequest>? change = null)
    {
        var request = new SetupSendCodeRequest
        {
            SetupToken = Token,
            OrganizationName = "Orlíci Jihlava z. s.",
            ICO = "12345678",
            Street = "Hlavní 1",
            City = "Jihlava",
            PostalCode = "586 01",
            OwnerEmail = OwnerEmail,
            Password = "Silne-heslo-1!",
            SmtpHost = "SMTP.Example.test",
            SmtpPort = 587,
            SmtpSecurity = OwnSmtpSecurity.StartTls,
            SmtpUsername = "tabor@example.test",
            SmtpPassword = SmtpPassword,
            FromEmail = "tabor@example.test",
            FromName = "Tábor Slunce"
        };
        change?.Invoke(request);
        return request;
    }

    private async Task<string> SendCodeAsync(Action<SetupSendCodeRequest>? change = null)
    {
        var (response, error, status) = await Service().SendCodeAsync(Wizard(change));
        Assert.That(status, Is.EqualTo(200), error);
        Assert.That(response!.Success, Is.True);
        return _sent.Last().VerificationCode!;
    }

    private static SetupCompleteRequest Complete(string code, string token = Token, string email = OwnerEmail) =>
        new() { SetupToken = token, OwnerEmail = email, Code = code };

    // ==================== status ====================

    [TestCase(0, false, true)]
    [TestCase(1, false, false)]
    [TestCase(1, true, true)]
    public async Task Status_IsOpenWhileNoOrganizerExists_AndTheTestSwitchKeepsItOpen(int organizers, bool switchOn, bool expected)
    {
        _organizerCount = organizers;
        _allowMultipleOrganizers = switchOn;

        Assert.That((await Service().GetStatusAsync()).Available, Is.EqualTo(expected));
    }

    // ==================== a closed setup, a wrong token ====================

    [Test]
    public async Task ClosedSetup_AnswersNotFound_ToEverybody_AndDoesNotLookAtTheToken()
    {
        _organizerCount = 1;

        var send = await Service().SendCodeAsync(Wizard(r => r.SetupToken = "spatny"));
        var complete = await Service().CompleteAsync(Complete("123456", token: "spatny"));

        Assert.Multiple(() =>
        {
            Assert.That(send.StatusCode, Is.EqualTo(404));
            Assert.That(send.Error, Is.EqualTo(SetupService.ClosedMessage));
            Assert.That(complete.StatusCode, Is.EqualTo(404));
            _tester.Verify(t => t.TestAsync(It.IsAny<OwnSmtpTestRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        });
    }

    [TestCase("")]
    [TestCase("spatny-token-0123456789")]
    public async Task WrongToken_IsRefused_BeforeAnythingIsLookedAtStoredOrSent(string token)
    {
        var send = await Service().SendCodeAsync(Wizard(r => r.SetupToken = token));
        var complete = await Service().CompleteAsync(Complete("123456", token));

        Assert.Multiple(() =>
        {
            Assert.That(send.StatusCode, Is.EqualTo(403));
            Assert.That(send.Error, Is.EqualTo(SetupService.TokenMessage));
            Assert.That(complete.StatusCode, Is.EqualTo(403));
            _tester.Verify(t => t.TestAsync(It.IsAny<OwnSmtpTestRequest>(), It.IsAny<CancellationToken>()), Times.Never);
            _users.Verify(u => u.ExistsByEmailAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            _users.Verify(u => u.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
        });
    }

    // ==================== sending the code ====================

    [Test]
    public async Task SendCode_SendsTheOwnerASixDigitCodeThroughTheNewServer()
    {
        var code = await SendCodeAsync();

        var request = _sent.Single();
        Assert.Multiple(() =>
        {
            Assert.That(code, Does.Match(@"^\d{6}$"));
            Assert.That(request.Recipient, Is.EqualTo(OwnerEmail));
            Assert.That(request.Host, Is.EqualTo("smtp.example.test"), "lower-cased");
            Assert.That(request.Port, Is.EqualTo(587));
            Assert.That(request.Username, Is.EqualTo("tabor@example.test"));
            Assert.That(request.Password, Is.EqualTo(SmtpPassword));
            Assert.That(request.FromEmail, Is.EqualTo("tabor@example.test"));
            Assert.That(request.FromName, Is.EqualTo("Tábor Slunce"));
        });
    }

    [Test]
    public async Task SendCode_ReturnsWhenTheCodeExpires()
    {
        var (response, _, _) = await Service().SendCodeAsync(Wizard());

        Assert.That(response!.ExpiresAt, Is.EqualTo(Now + SetupPendingStore.CodeLifetime));
    }

    [Test]
    public async Task SendCode_ServerWithoutALogin_SendsNoPassword()
    {
        await SendCodeAsync(r => { r.SmtpUsername = null; r.SmtpPassword = "ignorovane"; });

        Assert.Multiple(() =>
        {
            Assert.That(_sent.Single().Username, Is.Null);
            Assert.That(_sent.Single().Password, Is.Null);
        });
    }

    private static IEnumerable<TestCaseData> InvalidWizards()
    {
        yield return new TestCaseData((Action<SetupSendCodeRequest>)(r => r.OrganizationName = "   "), SetupService.OrganizationNameRequiredMessage).SetName("no organization name");
        yield return new TestCaseData((Action<SetupSendCodeRequest>)(r => r.OrganizationName = " A "), SetupService.OrganizationNameLengthMessage).SetName("organization name of one character after the trim");
        yield return new TestCaseData((Action<SetupSendCodeRequest>)(r => r.OrganizationName = new string('x', 121)), SetupService.OrganizationNameLengthMessage).SetName("organization name longer than its column");
        yield return new TestCaseData((Action<SetupSendCodeRequest>)(r => r.ICO = "123"), BillingDetailsValidator.InvalidIco).SetName("invalid ICO");
        yield return new TestCaseData((Action<SetupSendCodeRequest>)(r => r.OwnerEmail = "neni-email"), SetupService.OwnerEmailInvalidMessage).SetName("invalid owner e-mail");
        yield return new TestCaseData((Action<SetupSendCodeRequest>)(r => r.Password = "kratke"), SetupService.PasswordMessage).SetName("weak password");
        yield return new TestCaseData((Action<SetupSendCodeRequest>)(r => r.SmtpHost = " "), OrganizerMailSettingsService.HostRequiredError).SetName("no host");
        yield return new TestCaseData((Action<SetupSendCodeRequest>)(r => r.SmtpPort = 0), OrganizerMailSettingsService.HostRequiredError).SetName("no port");
        yield return new TestCaseData((Action<SetupSendCodeRequest>)(r => r.SmtpHost = "smtp.exa mple.test"), OrganizerMailSettingsService.HostInvalidError).SetName("a space in the host");
        yield return new TestCaseData((Action<SetupSendCodeRequest>)(r => r.SmtpHost = "user@smtp.example.test"), OrganizerMailSettingsService.HostInvalidError).SetName("a login in the host");
        yield return new TestCaseData((Action<SetupSendCodeRequest>)(r => r.SmtpSecurity = (OwnSmtpSecurity)99), SetupService.InvalidValueMessage).SetName("unknown security");
        yield return new TestCaseData((Action<SetupSendCodeRequest>)(r => r.FromEmail = " "), OrganizerMailSettingsService.FromRequiredError).SetName("no sender");
        yield return new TestCaseData((Action<SetupSendCodeRequest>)(r => r.FromEmail = "neni-email"), OrganizerMailSettingsService.FromInvalidError).SetName("invalid sender");
        yield return new TestCaseData((Action<SetupSendCodeRequest>)(r => r.FromName = "Tábor\r\nBcc: x"), OrganizerMailSettingsService.FromNameInvalidError).SetName("control characters in the sender name");
        yield return new TestCaseData((Action<SetupSendCodeRequest>)(r => r.SmtpPassword = null), OrganizerMailSettingsService.PasswordRequiredError).SetName("a login without a password");
    }

    [TestCaseSource(nameof(InvalidWizards))]
    public async Task SendCode_InvalidData_IsRefused_NothingIsSent(Action<SetupSendCodeRequest> change, string expectedError)
    {
        var (response, error, status) = await Service().SendCodeAsync(Wizard(change));

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(400));
            Assert.That(error, Is.EqualTo(expectedError));
            Assert.That(response, Is.Null);
            _tester.Verify(t => t.TestAsync(It.IsAny<OwnSmtpTestRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        });
    }

    [Test]
    public async Task SendCode_WithoutTheKeyOfThePasswords_IsAConflict()
    {
        var (_, error, status) = await Service(new SecretProtector(Options.Create(new MailSecretsSettings()))).SendCodeAsync(Wizard());

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(409));
            Assert.That(error, Is.EqualTo(SetupService.SecretsMissingMessage));
            _tester.Verify(t => t.TestAsync(It.IsAny<OwnSmtpTestRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        });
    }

    [Test]
    public async Task SendCode_EmailThatHasAnAccount_IsAConflict()
    {
        _users.Setup(u => u.ExistsByEmailAsync(OwnerEmail, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var (_, error, status) = await Service().SendCodeAsync(Wizard(r => r.OwnerEmail = "  Majitel@Example.test "));

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(409));
            Assert.That(error, Is.EqualTo(SetupService.EmailTakenMessage));
            _tester.Verify(t => t.TestAsync(It.IsAny<OwnSmtpTestRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        });
    }

    [Test]
    public async Task SendCode_HostThatThePolicyRefuses_SaysWhyAndSendsNothing()
    {
        _hostPolicy.Setup(p => p.ValidateAsync("smtp.example.test", 587, MailProtocol.Smtp, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new MailHostNotAllowedException(MailHostRejection.AddressNotAllowed));

        var (_, error, status) = await Service().SendCodeAsync(Wizard());

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(400));
            Assert.That(error, Is.EqualTo(MailHostRejectionTexts.For(MailHostRejection.AddressNotAllowed)));
            _tester.Verify(t => t.TestAsync(It.IsAny<OwnSmtpTestRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        });
    }

    // A server that did not deliver is a result with its category; nothing is stored, so there is no code to enter.
    [Test]
    public async Task SendCode_ServerThatDoesNotDeliver_ReturnsTheCategory_AndStoresNothing()
    {
        _testResult = OwnSmtpTestResult.Failed(EmailEventCategories.AuthenticationFailed);

        var (response, error, status) = await Service().SendCodeAsync(Wizard());
        var complete = await Service().CompleteAsync(Complete("123456"));

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(200), error);
            Assert.That(response!.Success, Is.False);
            Assert.That(response.Category, Is.EqualTo(EmailEventCategories.AuthenticationFailed));
            Assert.That(response.ExpiresAt, Is.Null);
            Assert.That(complete.StatusCode, Is.EqualTo(400));
            Assert.That(complete.Error, Is.EqualTo(SetupService.NoCodeMessage));
            _users.Verify(u => u.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
        });
    }

    [Test]
    public async Task SendCode_LimitsTheCodesPerEmail()
    {
        for (var i = 0; i < SetupPendingStore.MaxSendsPerWindow; i++)
        {
            await SendCodeAsync();
        }

        var (_, error, status) = await Service().SendCodeAsync(Wizard());

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(429));
            Assert.That(error, Is.EqualTo(SetupService.TooManyCodesMessage));
            Assert.That(_sent, Has.Count.EqualTo(SetupPendingStore.MaxSendsPerWindow));
        });
    }

    // ==================== entering the code ====================

    [Test]
    public async Task Complete_WithoutASentCode_IsRefused()
    {
        var (_, error, status) = await Service().CompleteAsync(Complete("123456"));

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(400));
            Assert.That(error, Is.EqualTo(SetupService.NoCodeMessage));
        });
    }

    [TestCase("")]
    [TestCase("12345")]
    [TestCase("1234567")]
    [TestCase("12a456")]
    public async Task Complete_CodeThatIsNotSixDigits_IsWrong(string code)
    {
        await SendCodeAsync();

        var (_, error, status) = await Service().CompleteAsync(Complete(code));

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(400));
            Assert.That(error, Is.EqualTo(SetupService.WrongCodeMessage));
        });
    }

    [Test]
    public async Task Complete_WrongCode_IsRefused_AndTheFifthUsesTheCodeUp()
    {
        var code = await SendCodeAsync();
        var wrong = code == "000000" ? "000001" : "000000";

        var errors = new List<string?>();
        for (var i = 0; i < SetupPendingStore.MaxAttempts; i++)
        {
            var (_, error, _) = await Service().CompleteAsync(Complete(wrong));
            errors.Add(error);
        }

        var right = await Service().CompleteAsync(Complete(code));

        Assert.Multiple(() =>
        {
            Assert.That(errors.Take(SetupPendingStore.MaxAttempts - 1), Is.All.EqualTo(SetupService.WrongCodeMessage));
            Assert.That(errors.Last(), Is.EqualTo(SetupService.TooManyAttemptsMessage));
            Assert.That(right.StatusCode, Is.EqualTo(400), "the right code of a used-up setup is no use");
            Assert.That(right.Error, Is.EqualTo(SetupService.NoCodeMessage));
            _users.Verify(u => u.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
        });
    }

    [Test]
    public async Task Complete_CodeOfAnotherEmail_IsWrong()
    {
        var code = await SendCodeAsync();

        var (_, _, status) = await Service().CompleteAsync(Complete(code, email: "jiny@example.test"));

        Assert.That(status, Is.EqualTo(400));
    }

    [Test]
    public async Task Complete_CodeMadeUnderAnotherToken_IsWrong()
    {
        var code = await SendCodeAsync();
        // The same e-mail and code, but this instance is now run with another token (a restart with a new one): the pending setup does not carry over.
        _token = new SetupTokenStore(
            Options.Create(new SetupSettings { Token = "druhy-token-z-prostredi-0123456789" }),
            Options.Create(new InstanceSettings { DataPath = _dataFolder }),
            new HostingEnvironment { EnvironmentName = "Production", ContentRootPath = Path.GetTempPath() },
            NullLogger<SetupTokenStore>.Instance);
        _token.Initialize(setupOpen: true);

        var (_, _, status) = await Service().CompleteAsync(Complete(code, token: "druhy-token-z-prostredi-0123456789"));

        Assert.That(status, Is.EqualTo(400));
    }

    [Test]
    public async Task Complete_CodeThatExpired_IsRefused()
    {
        var code = await SendCodeAsync();
        _time.Advance(SetupPendingStore.CodeLifetime);

        var (_, error, status) = await Service().CompleteAsync(Complete(code));

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(400));
            Assert.That(error, Is.EqualTo(SetupService.NoCodeMessage));
        });
    }

    [Test]
    public async Task Complete_CodeWorksOnce()
    {
        // The test switch keeps the setup (and the token) open, so the second try gets as far as the code.
        _allowMultipleOrganizers = true;
        var code = await SendCodeAsync();

        var first = await Service().CompleteAsync(Complete(code));
        var second = await Service().CompleteAsync(Complete(code));

        Assert.Multiple(() =>
        {
            Assert.That(first.StatusCode, Is.EqualTo(200), first.Error);
            Assert.That(second.StatusCode, Is.EqualTo(400));
            _users.Verify(u => u.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Once);
        });
    }

    // ==================== what the right code creates ====================

    [Test]
    public async Task Complete_CreatesTheVerifiedOwnerTheOrganizationAndTheVerifiedOwnSmtp_AndSignsTheOwnerIn()
    {
        var code = await SendCodeAsync();
        User? user = null;
        Organizer? organizer = null;
        OrganizerBillingInfo? billing = null;
        OrganizerMailSettings? mail = null;
        var order = new List<string>();
        _organizers.Setup(r => r.LockForSetupAsync(It.IsAny<CancellationToken>())).Callback(() => order.Add("lock")).Returns(Task.CompletedTask);
        _organizers.Setup(r => r.CountAllAsync(It.IsAny<CancellationToken>())).Callback(() => order.Add("count")).ReturnsAsync(0);
        _users.Setup(u => u.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()))
            .Callback<User, CancellationToken>((u, _) => user = u).ReturnsAsync((User u, CancellationToken _) => u);
        _organizers.Setup(r => r.AddAsync(It.IsAny<Organizer>(), It.IsAny<CancellationToken>()))
            .Callback<Organizer, CancellationToken>((o, _) => organizer = o).ReturnsAsync((Organizer o, CancellationToken _) => o);
        _billing.Setup(b => b.AddAsync(It.IsAny<OrganizerBillingInfo>(), It.IsAny<CancellationToken>()))
            .Callback<OrganizerBillingInfo, CancellationToken>((b, _) => billing = b).ReturnsAsync((OrganizerBillingInfo b, CancellationToken _) => b);
        _mailSettings.Setup(r => r.TryAddAsync(It.IsAny<OrganizerMailSettings>(), It.IsAny<CancellationToken>()))
            .Callback<OrganizerMailSettings, CancellationToken>((m, _) => mail = m).ReturnsAsync(true);

        var (response, error, status) = await Service().CompleteAsync(Complete(code));

        Assert.That(status, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(order, Is.EqualTo(new[] { "count", "lock", "count" }), "the check of the request, then the lock, then the check that nobody was faster");
            Assert.That(user!.Email, Is.EqualTo(OwnerEmail));
            Assert.That(user.Role, Is.EqualTo(UserRole.Organizer));
            Assert.That(user.EmailVerifiedAt, Is.EqualTo(Now));
            Assert.That(user.PasswordHash, Is.EqualTo("hashed:Silne-heslo-1!"));
            Assert.That(user.SecurityStamp, Is.Not.EqualTo(Guid.Empty));
            Assert.That(organizer!.UserId, Is.EqualTo(user.Id));
            Assert.That(organizer.OrganizationName, Is.EqualTo("Orlíci Jihlava z. s."));
            Assert.That(organizer.ContactEmail, Is.EqualTo(OwnerEmail));
            Assert.That(billing!.OrganizerId, Is.EqualTo(organizer.Id));
            Assert.That(billing.BillingName, Is.EqualTo("Orlíci Jihlava z. s."));
            Assert.That(billing.ICO, Is.EqualTo("12345678"));
            Assert.That((billing.Street, billing.City, billing.PostalCode), Is.EqualTo(("Hlavní 1", "Jihlava", "586 01")));
            Assert.That(mail!.OrganizerId, Is.EqualTo(organizer.Id));
            Assert.That(mail.Host, Is.EqualTo("smtp.example.test"));
            Assert.That(mail.Port, Is.EqualTo(587));
            Assert.That(mail.Username, Is.EqualTo("tabor@example.test"));
            Assert.That(mail.OwnFromEmail, Is.EqualTo("tabor@example.test"));
            Assert.That(mail.VerifiedAt, Is.EqualTo(Now), "the code came through it");
            Assert.That(mail.PasswordCipher, Is.Not.EqualTo(SmtpPassword));
            Assert.That(_secrets.Decrypt(mail.PasswordCipher!), Is.EqualTo(SmtpPassword));
            Assert.That(OrganizerMailSettingsRules.UsesOwnSmtp(mail), Is.True);
            Assert.That(response!.Token, Is.EqualTo("jwt"));
        });
    }

    [Test]
    public async Task Complete_WithoutBillingData_CreatesNoBillingInfo()
    {
        var code = await SendCodeAsync(r => { r.ICO = null; r.Street = " "; r.City = null; r.PostalCode = null; });

        var (_, error, status) = await Service().CompleteAsync(Complete(code));

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(200), error);
            _billing.Verify(b => b.AddAsync(It.IsAny<OrganizerBillingInfo>(), It.IsAny<CancellationToken>()), Times.Never);
        });
    }

    [Test]
    public async Task Complete_ClosesTheSetup_RetiresTheToken_AndForgetsOtherWizards()
    {
        var other = "druhy@example.test";
        await SendCodeAsync(r => r.OwnerEmail = other);
        var code = await SendCodeAsync();

        var (_, error, status) = await Service().CompleteAsync(Complete(code));

        Assert.That(status, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(_token.Matches(Token), Is.False, "the token goes with the setup");
            Assert.That(_pending.TakeIfCodeMatches(other, [1], Now).Result, Is.EqualTo(SetupCodeCheck.NoCode));
        });
    }

    // The test switch keeps the setup open so that the e2e flow can run it again on a stack that is shared: the token stays.
    [Test]
    public async Task Complete_WithTheTestSwitch_KeepsTheTokenValid()
    {
        _allowMultipleOrganizers = true;
        _organizerCount = 3;
        var code = await SendCodeAsync();

        var (_, error, status) = await Service().CompleteAsync(Complete(code));

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(200), error);
            Assert.That(_token.Matches(Token), Is.True);
        });
    }

    // The second of two setups that finish at once: the first created the organizer between the check of the request and the lock.
    [Test]
    public async Task Complete_OrganizerThatAppearedWhileWaitingForTheLock_FindsTheSetupClosed_AndCreatesNothing()
    {
        var code = await SendCodeAsync();
        _organizers.Setup(r => r.LockForSetupAsync(It.IsAny<CancellationToken>())).Callback(() => _organizerCount = 1).Returns(Task.CompletedTask);

        var (_, error, status) = await Service().CompleteAsync(Complete(code));

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(404));
            Assert.That(error, Is.EqualTo(SetupService.ClosedMessage));
            _users.Verify(u => u.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
            _organizers.Verify(r => r.AddAsync(It.IsAny<Organizer>(), It.IsAny<CancellationToken>()), Times.Never);
            _mailSettings.Verify(r => r.TryAddAsync(It.IsAny<OrganizerMailSettings>(), It.IsAny<CancellationToken>()), Times.Never);
        });
    }

    // The other wizard finished right after the check of the open setup of this one (its organizer committed, the codes void, the token retired): the token
    // and the code are checked under the lock with the open setup, so this one is told the setup is done, not that its token or its code is wrong.
    [Test]
    public async Task Complete_TheOtherWizardFinishedRightAfterTheCheckOfTheOpenSetup_FindsTheSetupClosed()
    {
        var code = await SendCodeAsync();
        var counts = 0;
        _organizers.Setup(r => r.CountAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() =>
        {
            if (counts++ > 0)
            {
                return 1;
            }

            _pending.Clear();
            _token.Retire();
            return 0;
        });

        var (_, error, status) = await Service().CompleteAsync(Complete(code));

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(404));
            Assert.That(error, Is.EqualTo(SetupService.ClosedMessage));
            _users.Verify(u => u.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
        });
    }

    // The same race a moment later, the one FirstRunSetupTests.TwoSetupsThatFinishAtOnce_CreateOneOrganization(False) hit now and then: this wizard's token was
    // still right, but the codes were void by the time its code was checked (400 "Kód vypršel" before the fix). An integration test cannot park a request there,
    // because the check of the code is under the lock now, so this one stands in for it.
    [Test]
    public async Task Complete_TheOtherWizardVoidedTheCodesRightAfterTheCheckOfTheOpenSetup_FindsTheSetupClosed()
    {
        var code = await SendCodeAsync();
        var counts = 0;
        _organizers.Setup(r => r.CountAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() =>
        {
            if (counts++ > 0)
            {
                return 1;
            }

            _pending.Clear();
            return 0;
        });

        var (_, error, status) = await Service().CompleteAsync(Complete(code));

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(404));
            Assert.That(error, Is.EqualTo(SetupService.ClosedMessage));
        });
    }

    [Test]
    public async Task Complete_EmailThatGotAnAccountMeanwhile_IsAConflict()
    {
        var code = await SendCodeAsync();
        _users.Setup(u => u.ExistsByEmailAsync(OwnerEmail, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var (_, error, status) = await Service().CompleteAsync(Complete(code));

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(409));
            Assert.That(error, Is.EqualTo(SetupService.EmailTakenMessage));
            _organizers.Verify(r => r.AddAsync(It.IsAny<Organizer>(), It.IsAny<CancellationToken>()), Times.Never);
        });
    }

    [Test]
    public async Task Complete_EmailThatTheUniqueIndexRefuses_IsAConflict()
    {
        var code = await SendCodeAsync();
        _users.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DuplicateAccountEmailException(new InvalidOperationException("duplicate")));

        var (_, _, status) = await Service().CompleteAsync(Complete(code));

        Assert.That(status, Is.EqualTo(409));
    }
}
