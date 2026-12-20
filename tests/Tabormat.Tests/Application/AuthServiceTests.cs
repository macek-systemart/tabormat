using System.Linq;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

[TestFixture]
public class AuthServiceTests
{
    private static readonly DateTime Now = new(2026, 10, 21, 8, 30, 0, DateTimeKind.Utc);
    private const string TestClientNetwork = "203.0.113.5";
    private const string InvalidCredentials = "Neplatný e-mail nebo heslo.";
    private const string InvalidResetToken = "Neplatný nebo expirovaný token pro reset hesla.";
    private const string InvalidRefreshToken = "Neplatný nebo expirovaný refresh token.";
    private const string WeakPassword = "Heslo nesplňuje požadavky. Musí mít alespoň 8 znaků.";
    private const string OrganizerRegistrationClosed = "Registrace pořadatele je na této instanci uzavřená. Organizaci zakládá majitel instance při prvním spuštění.";

    private Mock<IUserRepository> _userRepositoryMock = null!;
    private Mock<ILoginThrottleRepository> _loginThrottleRepositoryMock = null!;
    private Mock<IPasswordHasher> _passwordHasherMock = null!;
    private Mock<IPasswordConfirmationService> _passwordConfirmationMock = null!;
    private Mock<IJwtService> _jwtServiceMock = null!;
    private Mock<IPasswordResetTokenRepository> _passwordResetTokenRepositoryMock = null!;
    private Mock<IEmailQueueService> _emailQueueServiceMock = null!;
    private Mock<IEmailTemplateRenderer> _emailTemplateRendererMock = null!;
    private Mock<IOrganizerRepository> _organizerRepositoryMock = null!;
    private Mock<IOrganizerBillingRepository> _organizerBillingRepositoryMock = null!;
    private Mock<ICampRepository> _campRepositoryMock = null!;
    private Mock<IRefreshTokenRepository> _refreshTokenRepositoryMock = null!;
    private Mock<IEmailVerificationService> _emailVerificationMock = null!;
    private Mock<IUnitOfWork> _unitOfWorkMock = null!;
    private Mock<IApiKeyService> _apiKeysMock = null!;
    private FakeTimeProvider _timeProvider = null!;
    private AccountMailLimiter _accountMailLimiter = null!;
    private RecordingLogger<AuthService> _logger = null!;
    private AuthService _authService = null!;

    [SetUp]
    public void Setup()
    {
        _userRepositoryMock = new Mock<IUserRepository>();
        // Síť klienta není pro e-mail zamčená a strop účtu není vyčerpaný (LoginLockout), pokud test neříká jinak.
        _loginThrottleRepositoryMock = new Mock<ILoginThrottleRepository>();
        _loginThrottleRepositoryMock.Setup(x => x.TryReserveFailureAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _timeProvider = new FakeTimeProvider(new DateTimeOffset(Now));
        _accountMailLimiter = new AccountMailLimiter(_timeProvider);
        _passwordHasherMock = new Mock<IPasswordHasher>();
        _passwordConfirmationMock = new Mock<IPasswordConfirmationService>();
        _jwtServiceMock = new Mock<IJwtService>();
        _passwordResetTokenRepositoryMock = new Mock<IPasswordResetTokenRepository>();
        _passwordResetTokenRepositoryMock.Setup(x => x.GetActiveTokensByUserIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<PasswordResetToken>());
        _passwordResetTokenRepositoryMock.Setup(x => x.AddAsync(It.IsAny<PasswordResetToken>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PasswordResetToken t, CancellationToken _) => t);
        _emailQueueServiceMock = new Mock<IEmailQueueService>();
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _emailTemplateRendererMock = new Mock<IEmailTemplateRenderer>();
        _emailTemplateRendererMock.Setup(x => x.RenderAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((null as RenderedEmailResponse, "Template not found", 404));
        _organizerRepositoryMock = new Mock<IOrganizerRepository>();
        _organizerBillingRepositoryMock = new Mock<IOrganizerBillingRepository>();
        _organizerBillingRepositoryMock.Setup(x => x.AddAsync(It.IsAny<OrganizerBillingInfo>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((OrganizerBillingInfo b, CancellationToken _) => b);
        _campRepositoryMock = new Mock<ICampRepository>();
        _refreshTokenRepositoryMock = new Mock<IRefreshTokenRepository>();
        _refreshTokenRepositoryMock.Setup(x => x.AddAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((RefreshToken t, CancellationToken _) => t);
        _refreshTokenRepositoryMock.Setup(x => x.GetActiveTokensByUserIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<RefreshToken>());
        // A rotation runs its action in a transaction and revokes the old token only while it is still active.
        _refreshTokenRepositoryMock.Setup(x => x.TryExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns((Func<CancellationToken, Task<bool>> action, CancellationToken ct) => action(ct));
        _refreshTokenRepositoryMock.Setup(x => x.TryRevokeAsync(It.IsAny<Guid>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _emailVerificationMock = new Mock<IEmailVerificationService>();
        _emailVerificationMock.Setup(x => x.TrySendCodeAsync(It.IsAny<User>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        // The registration runs its writes in one transaction (D-059); the double just runs the action.
        _unitOfWorkMock = new Mock<IUnitOfWork>();
        _unitOfWorkMock.Setup(x => x.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns((Func<CancellationToken, Task<bool>> action, CancellationToken ct) => action(ct));
        _apiKeysMock = new Mock<IApiKeyService>();
        _logger = new RecordingLogger<AuthService>();
        _authService = CreateAuthService();
    }

    // The tests of the registration of an organizer run on an instance that allows it (the switch of the tests); the closed instance is the default of the settings.
    private AuthService CreateAuthService(bool allowMultipleOrganizers = true, bool demo = false)
    {
        var refreshTokenSettings = Options.Create(new RefreshTokenSettings { ExpirationDays = 7, MaxSessionDays = 30 });
        var frontendSettings = Options.Create(new FrontendSettings { BaseUrl = "http://localhost:5081" });
        return new AuthService(
            _userRepositoryMock.Object,
            _loginThrottleRepositoryMock.Object,
            _passwordHasherMock.Object,
            _passwordConfirmationMock.Object,
            _jwtServiceMock.Object,
            _passwordResetTokenRepositoryMock.Object,
            _emailQueueServiceMock.Object,
            _emailTemplateRendererMock.Object,
            _organizerRepositoryMock.Object,
            _organizerBillingRepositoryMock.Object,
            _campRepositoryMock.Object,
            _refreshTokenRepositoryMock.Object,
            _emailVerificationMock.Object,
            _unitOfWorkMock.Object,
            _accountMailLimiter,
            refreshTokenSettings,
            frontendSettings,
            Options.Create(new InstanceSettings { AllowMultipleOrganizers = allowMultipleOrganizers }),
            _timeProvider,
            new DemoMode(Options.Create(new DemoSettings { Enabled = demo })),
            _apiKeysMock.Object,
            _logger);
    }

    private static string Sha256(string raw) =>
        Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(raw)));

    private static User CreateUser(UserRole role = UserRole.Parent, string email = "test@example.com", string passwordHash = "hashedpassword") => new()
    {
        Id = Guid.NewGuid(),
        Email = email,
        PasswordHash = passwordHash,
        Role = role,
        EmailVerifiedAt = Now.AddDays(-10),
        CreatedAt = Now.AddDays(-10),
        UpdatedAt = Now.AddDays(-10)
    };

    /// <summary>A registration whose e-mail nobody has confirmed yet (D-059).</summary>
    private static User CreateUnverifiedUser(UserRole role = UserRole.Parent, string email = "test@example.com")
    {
        var user = CreateUser(role, email, "previous-hash");
        user.EmailVerifiedAt = null;
        return user;
    }

    private static RefreshToken CreateRefreshToken(Guid userId) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        TokenHash = Guid.NewGuid().ToString(),
        ExpiresAt = Now.AddDays(7),
        CreatedAt = Now.AddDays(-1),
        FamilyId = Guid.NewGuid(),
        SessionExpiresAt = Now.AddDays(29)
    };

    // ========== RegisterAsync ==========

    private User? _addedUser;
    private Organizer? _addedOrganizer;
    private OrganizerBillingInfo? _addedBilling;

    private void SetupRegistrationMocks()
    {
        _addedOrganizer = null;
        _userRepositoryMock.Setup(x => x.GetByEmailAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((User?)null);
        _passwordHasherMock.Setup(x => x.ValidatePasswordRequirements(It.IsAny<string>()))
            .Returns(true);
        _passwordHasherMock.Setup(x => x.HashPassword("Password123"))
            .Returns("hashedpassword");
        _userRepositoryMock.Setup(x => x.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()))
            .Callback<User, CancellationToken>((u, _) => _addedUser = u)
            .ReturnsAsync((User u, CancellationToken _) => u);
        _organizerRepositoryMock.Setup(x => x.AddAsync(It.IsAny<Organizer>(), It.IsAny<CancellationToken>()))
            .Callback<Organizer, CancellationToken>((o, _) => _addedOrganizer = o)
            .ReturnsAsync((Organizer o, CancellationToken _) => o);
        _organizerBillingRepositoryMock.Setup(x => x.AddAsync(It.IsAny<OrganizerBillingInfo>(), It.IsAny<CancellationToken>()))
            .Callback<OrganizerBillingInfo, CancellationToken>((b, _) => _addedBilling = b)
            .ReturnsAsync((OrganizerBillingInfo b, CancellationToken _) => b);
    }

    private static RegisterRequest OrganizerRequest() => new()
    {
        Email = "organizer@example.com",
        Password = "Password123",
        Role = UserRole.Organizer
    };

    // A parent registers without any consent. Organizer fields sent with a parent registration are ignored.
    [Test]
    public async Task RegisterAsync_Parent_StoresUserAtTheClockAndNoOrganizerProfile()
    {
        SetupRegistrationMocks();

        var (response, error, statusCode) = await _authService.RegisterAsync(new RegisterRequest
        {
            Email = "test@example.com",
            Password = "Password123",
            Role = UserRole.Parent,
            OrganizationName = "Should be ignored",
            BillingName = "Should be ignored too"
        });

        Assert.That(statusCode, Is.EqualTo(202));
        Assert.That(error, Is.Null);
        Assert.Multiple(() =>
        {
            Assert.That(_addedUser!.Email, Is.EqualTo("test@example.com"));
            Assert.That(_addedUser.PasswordHash, Is.EqualTo("hashedpassword"));
            Assert.That(_addedUser.Role, Is.EqualTo(UserRole.Parent));
            Assert.That(_addedUser.CreatedAt, Is.EqualTo(Now));
            Assert.That(_addedUser.UpdatedAt, Is.EqualTo(Now));
            Assert.That(_addedUser.EmailVerifiedAt, Is.Null, "a new account waits for the code (D-059)");

            Assert.That(response!.Message, Is.EqualTo(AuthService.RegistrationAcceptedMessage));
        });
        _userRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _organizerRepositoryMock.Verify(x => x.AddAsync(It.IsAny<Organizer>(), It.IsAny<CancellationToken>()), Times.Never);
        _organizerBillingRepositoryMock.Verify(x => x.AddAsync(It.IsAny<OrganizerBillingInfo>(), It.IsAny<CancellationToken>()), Times.Never);
        _emailVerificationMock.Verify(x => x.TrySendCodeAsync(_addedUser!, It.IsAny<CancellationToken>()), Times.Once);
        _emailVerificationMock.Verify(x => x.SendExistingAccountNoticeAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task RegisterAsync_OrganizerWithoutProfileFields_CreatesOrganizerWithDefaultsAndNoBilling()
    {
        SetupRegistrationMocks();

        var (response, error, statusCode) = await _authService.RegisterAsync(OrganizerRequest());

        Assert.That(statusCode, Is.EqualTo(202));
        Assert.That(error, Is.Null);
        Assert.Multiple(() =>
        {
            Assert.That(_addedOrganizer!.UserId, Is.EqualTo(_addedUser!.Id));
            Assert.That(_addedOrganizer.OrganizationName, Is.EqualTo("Nová organizace"));
            Assert.That(_addedOrganizer.ContactEmail, Is.EqualTo("organizer@example.com"));
            Assert.That(_addedOrganizer.ShortName, Is.Null);
            Assert.That(_addedOrganizer.ContactPhone, Is.Null);
            Assert.That(_addedOrganizer.CreatedAt, Is.EqualTo(Now));
            Assert.That(_addedUser.Role, Is.EqualTo(UserRole.Organizer));

            Assert.That(response!.Message, Is.EqualTo(AuthService.RegistrationAcceptedMessage));
        });
        _organizerRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _organizerBillingRepositoryMock.Verify(x => x.AddAsync(It.IsAny<OrganizerBillingInfo>(), It.IsAny<CancellationToken>()), Times.Never);
        _emailVerificationMock.Verify(x => x.TrySendCodeAsync(_addedUser!, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task RegisterAsync_OrganizerProfileFields_AreStoredTrimmed()
    {
        SetupRegistrationMocks();
        var request = OrganizerRequest();
        request.OrganizationName = "  Tábory Sluníčko  ";
        request.ShortName = "  Sluníčko  ";
        request.Website = " https://tabory.cz ";
        request.ContactEmail = " kontakt@tabor.cz ";
        request.ContactPhone = " +420 123 456 789 ";
        request.IsVatPayer = true;

        var (_, error, statusCode) = await _authService.RegisterAsync(request);

        Assert.That(statusCode, Is.EqualTo(202));
        Assert.That(error, Is.Null);
        Assert.Multiple(() =>
        {
            Assert.That(_addedOrganizer!.OrganizationName, Is.EqualTo("Tábory Sluníčko"));
            Assert.That(_addedOrganizer.ShortName, Is.EqualTo("Sluníčko"));
            Assert.That(_addedOrganizer.Website, Is.EqualTo("https://tabory.cz"));
            Assert.That(_addedOrganizer.ContactEmail, Is.EqualTo("kontakt@tabor.cz"));
            Assert.That(_addedOrganizer.ContactPhone, Is.EqualTo("+420 123 456 789"));
            Assert.That(_addedOrganizer.IsVatPayer, Is.True);
        });
    }

    [TestCase("  ", null)]
    [TestCase(null, "  ")]
    public async Task RegisterAsync_BlankOrganizationNameOrContactEmail_FallsBackToDefaults(string? organizationName, string? contactEmail)
    {
        SetupRegistrationMocks();
        var request = OrganizerRequest();
        request.OrganizationName = organizationName;
        request.ContactEmail = contactEmail;

        await _authService.RegisterAsync(request);

        Assert.That(_addedOrganizer!.OrganizationName, Is.EqualTo("Nová organizace"));
        Assert.That(_addedOrganizer.ContactEmail, Is.EqualTo("organizer@example.com"));
    }

    [Test]
    public async Task RegisterAsync_FullBillingInfo_IsStoredTrimmedForTheNewOrganizer()
    {
        SetupRegistrationMocks();
        var request = OrganizerRequest();
        request.BillingName = "  Tábory Sluníčko s.r.o.  ";
        request.ICO = "  12345678  ";
        request.DIC = "CZ12345678";
        request.Street = "  Hlavní 123  ";
        request.City = "Praha";
        request.PostalCode = "11000";
        request.Country = "SK";
        request.BankAccount = "123456789/0100";
        request.BankAccountIBAN = "CZ6508000000000123456789";

        await _authService.RegisterAsync(request);

        Assert.Multiple(() =>
        {
            Assert.That(_addedBilling!.OrganizerId, Is.EqualTo(_addedOrganizer!.Id));
            Assert.That(_addedBilling.BillingName, Is.EqualTo("Tábory Sluníčko s.r.o."));
            Assert.That(_addedBilling.ICO, Is.EqualTo("12345678"));
            Assert.That(_addedBilling.DIC, Is.EqualTo("CZ12345678"));
            Assert.That(_addedBilling.Street, Is.EqualTo("Hlavní 123"));
            Assert.That(_addedBilling.City, Is.EqualTo("Praha"));
            Assert.That(_addedBilling.PostalCode, Is.EqualTo("11000"));
            Assert.That(_addedBilling.Country, Is.EqualTo("SK"));
            Assert.That(_addedBilling.BankAccount, Is.EqualTo("123456789/0100"));
            Assert.That(_addedBilling.BankAccountIBAN, Is.EqualTo("CZ6508000000000123456789"));
        });
        _organizerBillingRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // Any one of the name / IČO / street creates the billing record; the country defaults to CZ, missing optional
    // fields stay null and missing required texts are empty.
    [TestCase("BillingName")]
    [TestCase("ICO")]
    [TestCase("Street")]
    public async Task RegisterAsync_SingleBillingField_CreatesBillingWithDefaults(string field)
    {
        SetupRegistrationMocks();
        var request = OrganizerRequest();
        switch (field)
        {
            case "BillingName": request.BillingName = "Test s.r.o."; break;
            case "ICO": request.ICO = "12345678"; break;
            case "Street": request.Street = "Hlavní 1"; break;
        }

        await _authService.RegisterAsync(request);

        Assert.Multiple(() =>
        {
            Assert.That(_addedBilling!.OrganizerId, Is.EqualTo(_addedOrganizer!.Id));
            Assert.That(_addedBilling.Country, Is.EqualTo("CZ"));
            Assert.That(_addedBilling.BillingName, Is.EqualTo(field == "BillingName" ? "Test s.r.o." : string.Empty));
            Assert.That(_addedBilling.ICO, Is.EqualTo(field == "ICO" ? "12345678" : null));
            Assert.That(_addedBilling.Street, Is.EqualTo(field == "Street" ? "Hlavní 1" : string.Empty));
            Assert.That(_addedBilling.City, Is.Empty);
            Assert.That(_addedBilling.DIC, Is.Null);
            Assert.That(_addedBilling.BankAccount, Is.Null);
            Assert.That(_addedBilling.BankAccountIBAN, Is.Null);
        });
    }

    // A1 (D-044): the e-mail is the account key, compared without regard to case and surrounding spaces, stored normalized.
    [Test]
    public async Task RegisterAsync_StoresTheEmailTrimmedAndLowerCase_AndChecksDuplicatesWithThatForm()
    {
        SetupRegistrationMocks();

        var (_, _, statusCode) = await _authService.RegisterAsync(
            new RegisterRequest { Email = "  Jana.Novak@Tabormat.TEST ", Password = "Password123", Role = UserRole.Parent });

        Assert.That(statusCode, Is.EqualTo(202));
        Assert.That(_addedUser!.Email, Is.EqualTo("jana.novak@tabormat.test"));
        _userRepositoryMock.Verify(x => x.GetByEmailAsync("jana.novak@tabormat.test", It.IsAny<CancellationToken>()), Times.Once);
    }

    // B-010: a refusal never depends on the account. Everything the request alone shows is refused before the lookup, so a
    // weak password answers 400 for a registered e-mail exactly as for a new one.
    [TestCase("AdminRole", "Registrace jako Admin není povolena.")]
    [TestCase("WeakPassword", WeakPassword)]
    [TestCase("OrganizerOnAClosedInstance", OrganizerRegistrationClosed)]
    public async Task RegisterAsync_Rejected_ReturnsExactErrorBeforeLookingUpTheAccount(string scenario, string expectedError)
    {
        SetupRegistrationMocks();
        _userRepositoryMock.Setup(x => x.GetByEmailAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(CreateUser());
        var request = new RegisterRequest { Email = "test@example.com", Password = "Password123", Role = UserRole.Parent };
        var authService = _authService;
        switch (scenario)
        {
            case "AdminRole":
                request.Role = UserRole.Admin;
                break;
            case "OrganizerOnAClosedInstance":
                request.Role = UserRole.Organizer;
                authService = CreateAuthService(allowMultipleOrganizers: false);
                break;
            case "WeakPassword":
                request.Password = "short";
                _passwordHasherMock.Setup(x => x.ValidatePasswordRequirements("short")).Returns(false);
                break;
        }

        var (response, error, statusCode) = await authService.RegisterAsync(request);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(statusCode, Is.EqualTo(400));
        _userRepositoryMock.Verify(x => x.GetByEmailAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _userRepositoryMock.Verify(x => x.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
        _userRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _emailVerificationMock.VerifyNoOtherCalls();
    }

    // One instance, one organization: the parent registers as before, and a closed instance writes no organizer profile for anybody.
    [Test]
    public async Task RegisterAsync_ParentOnAClosedInstance_IsAccepted()
    {
        SetupRegistrationMocks();
        _organizerRepositoryMock.Setup(x => x.CountAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);
        var closed = CreateAuthService(allowMultipleOrganizers: false);

        var (response, error, statusCode) = await closed.RegisterAsync(
            new RegisterRequest { Email = "rodic@example.com", Password = "Password123", Role = UserRole.Parent });

        Assert.That((statusCode, error), Is.EqualTo((202, (string?)null)));
        Assert.That(response!.Message, Is.EqualTo(AuthService.RegistrationAcceptedMessage));
        Assert.That(_addedUser!.Role, Is.EqualTo(UserRole.Parent));
        Assert.That(_addedOrganizer, Is.Null);
    }

    // Before the first-run setup (a closed instance without an organizer) nobody registers, and nothing is looked up or sent.
    [Test]
    public async Task RegisterAsync_ParentOnAClosedInstanceWithoutAnOrganizer_IsRefused()
    {
        SetupRegistrationMocks();
        _organizerRepositoryMock.Setup(x => x.CountAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(0);
        var closed = CreateAuthService(allowMultipleOrganizers: false);

        var (response, error, statusCode) = await closed.RegisterAsync(
            new RegisterRequest { Email = "rodic@example.com", Password = "Password123", Role = UserRole.Parent });

        Assert.That((response, error, statusCode), Is.EqualTo(((MessageResponse?)null, AuthService.InstanceNotSetUpMessage, 400)));
        _userRepositoryMock.Verify(x => x.GetByEmailAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _emailVerificationMock.VerifyNoOtherCalls();
    }

    // D-059 / B-010: a registered e-mail answers exactly like a new one (status and body), costs the same BCrypt and
    // only the e-mail tells the owner that the account exists; nothing about the account changes.
    [Test]
    public async Task RegisterAsync_ExistingVerifiedEmail_AnswersLikeANewOne_AndOnlySendsTheNotice()
    {
        SetupRegistrationMocks();
        var newAnswer = await _authService.RegisterAsync(
            new RegisterRequest { Email = "new@example.com", Password = "Password123", Role = UserRole.Parent });
        var existing = CreateUser(email: "test@example.com", passwordHash: "existing-hash");
        _userRepositoryMock.Setup(x => x.GetByEmailAsync("test@example.com", It.IsAny<CancellationToken>())).ReturnsAsync(existing);
        _userRepositoryMock.Invocations.Clear();
        _passwordHasherMock.Invocations.Clear();

        var existingAnswer = await _authService.RegisterAsync(
            new RegisterRequest { Email = "Test@Example.com", Password = "Password123", Role = UserRole.Organizer });

        Assert.Multiple(() =>
        {
            Assert.That(existingAnswer.StatusCode, Is.EqualTo(newAnswer.StatusCode));
            Assert.That(existingAnswer.Error, Is.EqualTo(newAnswer.Error));
            Assert.That(existingAnswer.Response!.Message, Is.EqualTo(newAnswer.Response!.Message));
            Assert.That(existing.PasswordHash, Is.EqualTo("existing-hash"), "the password stays");
            Assert.That(existing.Role, Is.EqualTo(UserRole.Parent), "the role stays");
        });
        _passwordHasherMock.Verify(x => x.HashPassword("Password123"), Times.Once);
        _emailVerificationMock.Verify(x => x.SendExistingAccountNoticeAsync(existing, It.IsAny<CancellationToken>()), Times.Once);
        _emailVerificationMock.Verify(x => x.TrySendCodeAsync(existing, It.IsAny<CancellationToken>()), Times.Never);
        _userRepositoryMock.Verify(x => x.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
        _userRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _organizerRepositoryMock.Verify(x => x.AddAsync(It.IsAny<Organizer>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // B-193: anyone can register the address of somebody else again and again, from many IP addresses; the owner gets at most three notices an hour, and the
    // registration over the limit answers exactly like the others.
    [Test]
    public async Task RegisterAsync_ExistingVerifiedEmail_SendsAtMostThreeNoticesAnHour_AndAnswersTheSame()
    {
        SetupRegistrationMocks();
        var existing = CreateUser(email: "test@example.com", passwordHash: "existing-hash");
        _userRepositoryMock.Setup(x => x.GetByEmailAsync("test@example.com", It.IsAny<CancellationToken>())).ReturnsAsync(existing);
        var request = new RegisterRequest { Email = "Test@Example.com", Password = "Password123", Role = UserRole.Parent };

        var answers = new List<(MessageResponse? Response, string? Error, int StatusCode)>();
        for (var i = 0; i < 5; i++)
        {
            answers.Add(await _authService.RegisterAsync(request));
        }

        Assert.That(answers.Select(a => (a.StatusCode, a.Error, a.Response!.Message)).Distinct().Single(),
            Is.EqualTo((202, (string?)null, AuthService.RegistrationAcceptedMessage)));
        _emailVerificationMock.Verify(x => x.SendExistingAccountNoticeAsync(existing, It.IsAny<CancellationToken>()), Times.Exactly(AccountMailLimiter.PerHour));
        _passwordHasherMock.Verify(x => x.HashPassword("Password123"), Times.Exactly(5), "the one over the limit costs the same BCrypt");

        _timeProvider.Advance(TimeSpan.FromHours(1));
        await _authService.RegisterAsync(request);
        _emailVerificationMock.Verify(x => x.SendExistingAccountNoticeAsync(existing, It.IsAny<CancellationToken>()), Times.Exactly(AccountMailLimiter.PerHour + 1));
    }

    // The transaction of a registration is run again after a transient failure of the database: the notice of the retry is the same notice, and a registration
    // that fails for good gives its slot back.
    [Test]
    public async Task RegisterAsync_TheNoticeOfARetriedTransaction_TakesOneSlot_AndAFailedRegistrationGivesItBack()
    {
        SetupRegistrationMocks();
        var existing = CreateUser(email: "test@example.com", passwordHash: "existing-hash");
        _userRepositoryMock.Setup(x => x.GetByEmailAsync("test@example.com", It.IsAny<CancellationToken>())).ReturnsAsync(existing);
        var request = new RegisterRequest { Email = "test@example.com", Password = "Password123", Role = UserRole.Parent };
        _unitOfWorkMock.Setup(x => x.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns(async (Func<CancellationToken, Task<bool>> action, CancellationToken ct) =>
            {
                await action(ct);
                await action(ct);
                return await action(ct);
            });

        await _authService.RegisterAsync(request);

        Assert.That(_accountMailLimiter.TryAcquire(AccountMail.ExistingAccountNotice, "test@example.com"), Is.True, "the second slot");
        Assert.That(_accountMailLimiter.TryAcquire(AccountMail.ExistingAccountNotice, "test@example.com"), Is.True, "the third slot");
        Assert.That(_accountMailLimiter.TryAcquire(AccountMail.ExistingAccountNotice, "test@example.com"), Is.False);

        _timeProvider.Advance(TimeSpan.FromHours(1));
        _unitOfWorkMock.Setup(x => x.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns(async (Func<CancellationToken, Task<bool>> action, CancellationToken ct) =>
            {
                await action(ct);
                throw new InvalidOperationException("the commit failed");
            });

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await _authService.RegisterAsync(request));
        var taken = Enumerable.Range(0, 4).Select(_ => _accountMailLimiter.TryAcquire(AccountMail.ExistingAccountNotice, "test@example.com")).ToList();
        Assert.That(taken, Is.EqualTo(new[] { true, true, true, false }), "the failed registration gave its slot back");
    }

    // Nobody has proven the mailbox of an unverified account: the newest registration replaces the previous one (its
    // password, role and organizer profile) and gets a new code, so a password chosen by whoever registered someone else's
    // address first does not survive the owner's verification.
    [Test]
    public async Task RegisterAsync_ExistingUnverifiedEmail_ReplacesThePreviousRegistration_AndSendsANewCode()
    {
        SetupRegistrationMocks();
        var unverified = CreateUnverifiedUser(UserRole.Organizer);
        var previousProfile = new Organizer { Id = Guid.NewGuid(), UserId = unverified.Id, OrganizationName = "Cizí" };
        var previousStamp = unverified.SecurityStamp;
        _userRepositoryMock.Setup(x => x.GetByEmailAsync("test@example.com", It.IsAny<CancellationToken>())).ReturnsAsync(unverified);
        _organizerRepositoryMock.Setup(x => x.GetByUserIdAsync(unverified.Id, It.IsAny<CancellationToken>())).ReturnsAsync(previousProfile);

        var (response, _, statusCode) = await _authService.RegisterAsync(new RegisterRequest
        {
            Email = "test@example.com", Password = "Password123", Role = UserRole.Parent
        });

        Assert.Multiple(() =>
        {
            Assert.That(statusCode, Is.EqualTo(202));
            Assert.That(response!.Message, Is.EqualTo(AuthService.RegistrationAcceptedMessage));
            Assert.That(unverified.PasswordHash, Is.EqualTo("hashedpassword"), "the new registration's password");
            Assert.That(unverified.Role, Is.EqualTo(UserRole.Parent));
            Assert.That(unverified.CreatedAt, Is.EqualTo(Now));
            Assert.That(unverified.SecurityStamp, Is.Not.EqualTo(previousStamp));
            Assert.That(unverified.EmailVerifiedAt, Is.Null, "still waits for the code");
        });
        _organizerRepositoryMock.Verify(x => x.Remove(previousProfile), Times.Once);
        _organizerRepositoryMock.Verify(x => x.AddAsync(It.IsAny<Organizer>(), It.IsAny<CancellationToken>()), Times.Never);
        _userRepositoryMock.Verify(x => x.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
        _userRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _emailVerificationMock.Verify(x => x.TrySendCodeAsync(unverified, It.IsAny<CancellationToken>()), Times.Once);
        _emailVerificationMock.Verify(x => x.SendExistingAccountNoticeAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // Every replacement revokes the open codes of the previous registration, also when the hourly limit leaves the new
    // registration without a code: no code issued before may verify it (and it is revoked before the new code is sent).
    [TestCase(true)]
    [TestCase(false)]
    public async Task RegisterAsync_ExistingUnverifiedEmail_RevokesThePreviousCodes_WhetherOrNotANewOneIsSent(bool newCodeSent)
    {
        SetupRegistrationMocks();
        var unverified = CreateUnverifiedUser();
        _userRepositoryMock.Setup(x => x.GetByEmailAsync("test@example.com", It.IsAny<CancellationToken>())).ReturnsAsync(unverified);
        var calls = new List<string>();
        _emailVerificationMock.Setup(x => x.RevokeCodesAsync(unverified, It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("revoke")).Returns(Task.CompletedTask);
        _emailVerificationMock.Setup(x => x.TrySendCodeAsync(unverified, It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("send")).ReturnsAsync(newCodeSent);

        var (_, _, statusCode) = await _authService.RegisterAsync(new RegisterRequest
        {
            Email = "test@example.com", Password = "Password123", Role = UserRole.Parent
        });

        Assert.That(statusCode, Is.EqualTo(202));
        Assert.That(calls, Is.EqualTo(new[] { "revoke", "send" }));
    }

    [Test]
    public async Task RegisterAsync_ExistingUnverifiedParentRegisteringAsOrganizer_GetsTheNewOrganizerProfile()
    {
        SetupRegistrationMocks();
        var unverified = CreateUnverifiedUser(UserRole.Parent, "organizer@example.com");
        _userRepositoryMock.Setup(x => x.GetByEmailAsync("organizer@example.com", It.IsAny<CancellationToken>())).ReturnsAsync(unverified);

        var request = OrganizerRequest();
        request.OrganizationName = "Tábory Sluníčko";
        await _authService.RegisterAsync(request);

        Assert.That(unverified.Role, Is.EqualTo(UserRole.Organizer));
        Assert.That(_addedOrganizer!.UserId, Is.EqualTo(unverified.Id));
        Assert.That(_addedOrganizer.OrganizationName, Is.EqualTo("Tábory Sluníčko"));
        _organizerRepositoryMock.Verify(x => x.Remove(It.IsAny<Organizer>()), Times.Never);
    }

    // Two registrations of the same new e-mail at once: the loser hits the unique index and answers like any other.
    [Test]
    public async Task RegisterAsync_ConcurrentRegistrationOfTheSameEmail_AnswersTheSame()
    {
        SetupRegistrationMocks();
        _userRepositoryMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DuplicateAccountEmailException(new InvalidOperationException("unique index")));

        var (response, error, statusCode) = await _authService.RegisterAsync(
            new RegisterRequest { Email = "test@example.com", Password = "Password123", Role = UserRole.Parent });

        Assert.That(statusCode, Is.EqualTo(202));
        Assert.That(error, Is.Null);
        Assert.That(response!.Message, Is.EqualTo(AuthService.RegistrationAcceptedMessage));
        _emailVerificationMock.Verify(x => x.TrySendCodeAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // The account, its profile and the code e-mail are written in one transaction: no account without its e-mail.
    [Test]
    public async Task RegisterAsync_WritesTheAccountAndTheEmailInOneTransaction()
    {
        SetupRegistrationMocks();
        var insideTransaction = false;
        var sentInside = false;
        _unitOfWorkMock.Setup(x => x.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns(async (Func<CancellationToken, Task<bool>> action, CancellationToken ct) =>
            {
                insideTransaction = true;
                try { return await action(ct); }
                finally { insideTransaction = false; }
            });
        _emailVerificationMock.Setup(x => x.TrySendCodeAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()))
            .Callback(() => sentInside = insideTransaction)
            .ReturnsAsync(true);

        await _authService.RegisterAsync(new RegisterRequest { Email = "test@example.com", Password = "Password123", Role = UserRole.Parent });

        Assert.That(sentInside, Is.True);
    }

    // Regression (I7a-backend#4): [EmailAddress] let through contact e-mails MimeKit cannot use, so the e-mail worker
    // silently dropped the organizer's Reply-To.
    [TestCase("a@b")]
    [TestCase("jan novak@x.cz")]
    [TestCase("x@y.cz, z@w.cz")]
    [TestCase("<a@b.cz>")]
    public async Task RegisterAsync_OrganizerWithInvalidContactEmail_Returns400AndCreatesNothing(string contactEmail)
    {
        SetupRegistrationMocks();
        var request = OrganizerRequest();
        request.ContactEmail = contactEmail;

        var (response, error, statusCode) = await _authService.RegisterAsync(request);

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("Kontaktní e-mail musí být jedna platná e-mailová adresa, například info@tabor.cz."));
        _userRepositoryMock.Verify(x => x.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
        _organizerRepositoryMock.Verify(x => x.AddAsync(It.IsAny<Organizer>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ========== LoginAsync ==========

    private void SetupLoginUser(User user, string password = "Password123", bool passwordMatches = true)
    {
        _userRepositoryMock.Setup(x => x.GetByEmailAsync(user.Email, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _passwordHasherMock.Setup(x => x.VerifyPassword(password, user.PasswordHash))
            .Returns(passwordMatches);
    }

    [Test]
    public async Task LoginAsync_WithValidCredentials_ReturnsSessionAndStoresOnlyTheRefreshTokenHash()
    {
        var user = CreateUser();
        SetupLoginUser(user);
        _jwtServiceMock.Setup(x => x.GenerateToken(user, null, null, It.IsAny<DateTime?>()))
            .Returns("jwt-token-string");
        RefreshToken? stored = null;
        _refreshTokenRepositoryMock.Setup(x => x.AddAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()))
            .Callback<RefreshToken, CancellationToken>((t, _) => stored = t);

        var (response, error, statusCode) = await _authService.LoginAsync(
            new LoginRequest { Email = "test@example.com", Password = "Password123" }, TestClientNetwork);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.Token, Is.EqualTo("jwt-token-string"));
            Assert.That(response.UserId, Is.EqualTo(user.Id));
            Assert.That(response.Email, Is.EqualTo("test@example.com"));
            Assert.That(response.Role, Is.EqualTo(UserRole.Parent));
            Assert.That(response.OrganizerId, Is.Null);
            Assert.That(response.RefreshToken, Is.Not.Empty);
            // Only the SHA-256 hash of the refresh token is stored — a leaked table does not hand out sessions
            Assert.That(stored!.UserId, Is.EqualTo(user.Id));
            Assert.That(stored.TokenHash, Is.EqualTo(Sha256(response.RefreshToken)));
            Assert.That(stored.TokenHash, Is.Not.EqualTo(response.RefreshToken));
            Assert.That(stored.RevokedAt, Is.Null);
            Assert.That(stored.CreatedAt, Is.EqualTo(Now));
            Assert.That(stored.ExpiresAt, Is.EqualTo(Now.AddDays(7)), "RefreshTokenSettings.ExpirationDays");
            // A login starts a new session with an absolute end that rotation cannot move (audit B2)
            Assert.That(stored.FamilyId, Is.Not.EqualTo(Guid.Empty));
            Assert.That(stored.SessionExpiresAt, Is.EqualTo(Now.AddDays(30)), "RefreshTokenSettings.MaxSessionDays");
        });
        _refreshTokenRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // The password was entered now: the access token says so (auth_time), and the consent of an AI application relies on it (D-119).
    [Test]
    public async Task LoginAsync_PutsTheMomentOfTheSignInIntoTheAccessToken()
    {
        var user = CreateUser();
        SetupLoginUser(user);

        await _authService.LoginAsync(new LoginRequest { Email = user.Email, Password = "Password123" }, TestClientNetwork);

        _jwtServiceMock.Verify(x => x.GenerateToken(user, It.IsAny<Guid?>(), It.IsAny<string?>(), Now), Times.Once);
    }

    [TestCase(UserRole.Organizer)]
    [TestCase(UserRole.Admin)]
    [TestCase(UserRole.Parent)]
    public async Task LoginAsync_ReturnsTheUsersRole(UserRole role)
    {
        var user = CreateUser(role);
        SetupLoginUser(user);
        if (role == UserRole.Organizer)
            _organizerRepositoryMock.Setup(x => x.GetByUserIdAsync(user.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new Organizer { Id = Guid.NewGuid(), UserId = user.Id });

        var (response, _, _) = await _authService.LoginAsync(new LoginRequest { Email = user.Email, Password = "Password123" }, TestClientNetwork);

        Assert.That(response!.Role, Is.EqualTo(role));
    }

    [Test]
    public async Task OrganizerWithoutOwnershipOrActiveMembership_CannotSignInOrRefresh()
    {
        var user = CreateUser(UserRole.Organizer);
        SetupLoginUser(user);
        SetupStoredRefreshToken("old-token", user, Now.AddDays(7));
        var login = await _authService.LoginAsync(new LoginRequest { Email = user.Email, Password = "Password123" }, TestClientNetwork);
        var refresh = await _authService.RefreshTokenAsync(new RefreshTokenRequest { RefreshToken = "old-token" });
        Assert.That(login.StatusCode, Is.EqualTo(401));
        Assert.That(refresh.StatusCode, Is.EqualTo(401));
        _refreshTokenRepositoryMock.Verify(x => x.AddAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestCase(TeamRole.Leader)]
    [TestCase(TeamRole.Viewer)]
    public async Task Member_LoginRefreshAndMe_UseThePersonAndTheSharedOrganization(TeamRole role)
    {
        var user = CreateUser(UserRole.Organizer);
        var org = new Organizer { Id = Guid.NewGuid(), UserId = Guid.NewGuid(), OrganizationName = "Spolek" };
        var member = new OrganizerMember { UserId = user.Id, OrganizerId = org.Id, FullName = "Alex Test", Role = role, IsActive = true };
        SetupLoginUser(user);
        SetupStoredRefreshToken("team-token", user, Now.AddDays(7));
        _userRepositoryMock.Setup(x => x.GetByIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        _organizerRepositoryMock.Setup(x => x.GetActiveMemberAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(member);
        _organizerRepositoryMock.Setup(x => x.GetByIdAsync(org.Id, It.IsAny<CancellationToken>())).ReturnsAsync(org);
        var login = await _authService.LoginAsync(new LoginRequest { Email = user.Email, Password = "Password123" }, TestClientNetwork);
        var refresh = await _authService.RefreshTokenAsync(new RefreshTokenRequest { RefreshToken = "team-token" });
        var me = await _authService.GetCurrentUserAsync(user.Id);
        foreach (var response in new[] { login.Response, refresh.Response })
        {
            Assert.That(response!.UserId, Is.EqualTo(user.Id));
            Assert.That(response.OrganizerId, Is.EqualTo(org.Id));
            Assert.That(response.TeamRole, Is.EqualTo(role));
            Assert.That(response.FullName, Is.EqualTo(member.FullName));
        }
        Assert.That(me.Response!.TeamRole, Is.EqualTo(role));
        Assert.That(me.Response.TeamMemberName, Is.EqualTo(member.FullName));
        Assert.That(me.Response.OrganizerName, Is.EqualTo(org.OrganizationName));
    }

    [Test]
    public async Task LoginAsync_OrganizerWithProfile_PutsOrganizerIntoTokenAndResponse()
    {
        var user = CreateUser(UserRole.Organizer, "organizer@example.com");
        var organizer = new Organizer { Id = Guid.NewGuid(), UserId = user.Id, OrganizationName = "Test Camp Org" };
        SetupLoginUser(user);
        _organizerRepositoryMock.Setup(x => x.GetByUserIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(organizer);
        _jwtServiceMock.Setup(x => x.GenerateToken(user, organizer.Id, "Test Camp Org", It.IsAny<DateTime?>()))
            .Returns("organizer-jwt");

        var (response, _, statusCode) = await _authService.LoginAsync(
            new LoginRequest { Email = "organizer@example.com", Password = "Password123" }, TestClientNetwork);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Token, Is.EqualTo("organizer-jwt"));
        Assert.That(response.OrganizerId, Is.EqualTo(organizer.Id));
        Assert.That(response.FullName, Is.EqualTo("Test Camp Org"));
    }

    // D-092: the menu of the frontend names itself after the types of the events of the context of the user.
    [Test]
    public async Task LoginAsync_Organizer_ReturnsTheTypesOfHisOwnEvents()
    {
        var user = CreateUser(UserRole.Organizer, "organizer@example.com");
        var organizer = new Organizer { Id = Guid.NewGuid(), UserId = user.Id, OrganizationName = "Test Camp Org" };
        SetupLoginUser(user);
        _organizerRepositoryMock.Setup(x => x.GetByUserIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(organizer);
        _campRepositoryMock.Setup(x => x.GetEventTypesAsync(organizer.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync([EventType.Training, EventType.Other]);

        var (response, _, _) = await _authService.LoginAsync(
            new LoginRequest { Email = "organizer@example.com", Password = "Password123" }, TestClientNetwork);

        Assert.That(response!.EventTypes, Is.EquivalentTo(new[] { EventType.Training, EventType.Other }));
    }

    [Test]
    public async Task LoginAsync_OrganizerWithoutEvents_ReturnsAKnownEmptyContext()
    {
        var user = CreateUser(UserRole.Organizer, "organizer@example.com");
        var organizer = new Organizer { Id = Guid.NewGuid(), UserId = user.Id, OrganizationName = "Test Camp Org" };
        SetupLoginUser(user);
        _organizerRepositoryMock.Setup(x => x.GetByUserIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(organizer);
        _campRepositoryMock.Setup(x => x.GetEventTypesAsync(organizer.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);

        var (response, _, _) = await _authService.LoginAsync(
            new LoginRequest { Email = "organizer@example.com", Password = "Password123" }, TestClientNetwork);

        Assert.That(response!.EventTypes, Is.Not.Null.And.Empty);
    }

    [Test]
    public async Task LoginAsync_Admin_ReturnsTheTypesOfTheWholePlatform()
    {
        var user = CreateUser(UserRole.Admin, "admin@example.com");
        SetupLoginUser(user);
        _campRepositoryMock.Setup(x => x.GetEventTypesAsync(null, It.IsAny<CancellationToken>()))
            .ReturnsAsync([EventType.Camp, EventType.Training]);

        var (response, _, _) = await _authService.LoginAsync(
            new LoginRequest { Email = "admin@example.com", Password = "Password123" }, TestClientNetwork);

        Assert.That(response!.EventTypes, Is.EquivalentTo(new[] { EventType.Camp, EventType.Training }));
    }

    [Test]
    public async Task LoginAsync_Parent_HasNoEventTypesAndAsksForNone()
    {
        var user = CreateUser(UserRole.Parent, "parent@example.com");
        SetupLoginUser(user);

        var (response, _, _) = await _authService.LoginAsync(
            new LoginRequest { Email = "parent@example.com", Password = "Password123" }, TestClientNetwork);

        Assert.That(response!.EventTypes, Is.Null);
        _campRepositoryMock.Verify(x => x.GetEventTypesAsync(It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // Unknown e-mail and wrong password get the same answer (security: the e-mail's existence is not revealed) and
    // neither issues a token, a refresh token or a successful-login record.
    [TestCase(true)]
    [TestCase(false)]
    public async Task LoginAsync_WrongPasswordOrUnknownEmail_Returns401WithTheSameMessageAndIssuesNothing(bool accountExists)
    {
        var user = CreateUser();
        if (accountExists)
            SetupLoginUser(user, "WrongPassword", passwordMatches: false);
        else
            _userRepositoryMock.Setup(x => x.GetByEmailAsync(user.Email, It.IsAny<CancellationToken>())).ReturnsAsync((User?)null);

        var (response, error, statusCode) = await _authService.LoginAsync(
            new LoginRequest { Email = user.Email, Password = "WrongPassword" }, TestClientNetwork);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(InvalidCredentials));
        Assert.That(statusCode, Is.EqualTo(401));
        _jwtServiceMock.Verify(x => x.GenerateToken(It.IsAny<User>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<DateTime?>()), Times.Never);
        _refreshTokenRepositoryMock.Verify(x => x.AddAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()), Times.Never);
        _organizerRepositoryMock.Verify(x => x.GetByUserIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _loginThrottleRepositoryMock.Verify(x => x.RecordSuccessAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // D-059: an unverified account does not sign in. With the right password it gets a distinct 403 offering the code
    // (only someone who knows the password learns the account exists); the right password still clears the failure count.
    [Test]
    public async Task LoginAsync_UnverifiedAccountWithTheRightPassword_Returns403AndIssuesNothing()
    {
        var user = CreateUnverifiedUser();
        SetupLoginUser(user, passwordMatches: true);

        var (response, error, statusCode) = await _authService.LoginAsync(
            new LoginRequest { Email = user.Email, Password = "Password123" }, TestClientNetwork);

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(403));
        Assert.That(error, Is.EqualTo(AuthService.EmailNotVerifiedMessage));
        _jwtServiceMock.Verify(x => x.GenerateToken(It.IsAny<User>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<DateTime?>()), Times.Never);
        _refreshTokenRepositoryMock.Verify(x => x.AddAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()), Times.Never);
        _loginThrottleRepositoryMock.Verify(x => x.RecordSuccessAsync(LoginLockout.AccountKey(user.Email), TestClientNetwork, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task LoginAsync_UnverifiedAccountWithAWrongPassword_Returns401LikeAnyWrongPassword()
    {
        var user = CreateUnverifiedUser();
        _userRepositoryMock.Setup(x => x.GetByEmailAsync(user.Email, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        _passwordHasherMock.Setup(x => x.VerifyPassword("WrongPassword", "previous-hash")).Returns(false);

        var (response, error, statusCode) = await _authService.LoginAsync(
            new LoginRequest { Email = user.Email, Password = "WrongPassword" }, TestClientNetwork);

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(401));
        Assert.That(error, Is.EqualTo(InvalidCredentials));
    }

    // ========== VerifyEmailAsync / ResendVerificationCodeAsync (D-059) ==========

    // The right code verifies the e-mail and signs in: the same answer as a login, a new session saved with the verification.
    [Test]
    public async Task VerifyEmailAsync_RightCode_VerifiesTheAccountAndSignsIn()
    {
        var user = CreateUnverifiedUser();
        _userRepositoryMock.Setup(x => x.GetByEmailAsync(" Test@Example.com ", It.IsAny<CancellationToken>())).ReturnsAsync(user);
        _emailVerificationMock.Setup(x => x.CheckCodeAsync(user, "123456", "Password123", It.IsAny<CancellationToken>())).ReturnsAsync(VerificationCodeCheck.Verified);
        _jwtServiceMock.Setup(x => x.GenerateToken(user, null, null, It.IsAny<DateTime?>())).Returns("jwt-after-verification");
        RefreshToken? stored = null;
        _refreshTokenRepositoryMock.Setup(x => x.AddAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()))
            .Callback<RefreshToken, CancellationToken>((t, _) => stored = t);
        var verifiedAtSave = false;
        _userRepositoryMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => verifiedAtSave = user.EmailVerifiedAt == Now && stored is not null)
            .Returns(Task.CompletedTask);

        var (response, error, statusCode) = await _authService.VerifyEmailAsync(
            new VerifyEmailRequest { Email = " Test@Example.com ", Code = " 123 456 ", Password = "Password123" });

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.Token, Is.EqualTo("jwt-after-verification"));
            Assert.That(response.UserId, Is.EqualTo(user.Id));
            Assert.That(response.Role, Is.EqualTo(UserRole.Parent));
            Assert.That(stored!.TokenHash, Is.EqualTo(Sha256(response.RefreshToken)));
            Assert.That(user.EmailVerifiedAt, Is.EqualTo(Now));
            Assert.That(verifiedAtSave, Is.True, "the verification and the session are saved together");
        });
    }

    // The code is checked together with the password, so the verification is a sign-in with the password too.
    [Test]
    public async Task VerifyEmailAsync_PutsTheMomentOfTheSignInIntoTheAccessToken()
    {
        var user = CreateUnverifiedUser();
        _userRepositoryMock.Setup(x => x.GetByEmailAsync("test@example.com", It.IsAny<CancellationToken>())).ReturnsAsync(user);
        _emailVerificationMock.Setup(x => x.CheckCodeAsync(user, "123456", "Password123", It.IsAny<CancellationToken>())).ReturnsAsync(VerificationCodeCheck.Verified);

        await _authService.VerifyEmailAsync(new VerifyEmailRequest { Email = "test@example.com", Code = "123456", Password = "Password123" });

        _jwtServiceMock.Verify(x => x.GenerateToken(user, It.IsAny<Guid?>(), It.IsAny<string?>(), Now), Times.Once);
    }

    [TestCase(VerificationCodeCheck.Wrong, AuthService.WrongCodeMessage)]
    [TestCase(VerificationCodeCheck.Expired, AuthService.ExpiredCodeMessage)]
    [TestCase(VerificationCodeCheck.TooManyAttempts, AuthService.TooManyAttemptsMessage)]
    public async Task VerifyEmailAsync_RefusedCode_Returns400WithItsMessageAndVerifiesNothing(VerificationCodeCheck check, string expectedError)
    {
        var user = CreateUnverifiedUser();
        _userRepositoryMock.Setup(x => x.GetByEmailAsync(user.Email, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        _emailVerificationMock.Setup(x => x.CheckCodeAsync(user, "123456", "Password123", It.IsAny<CancellationToken>())).ReturnsAsync(check);

        var (response, error, statusCode) = await _authService.VerifyEmailAsync(new VerifyEmailRequest { Email = user.Email, Code = "123456", Password = "Password123" });

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(user.EmailVerifiedAt, Is.Null);
        _refreshTokenRepositoryMock.Verify(x => x.AddAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()), Times.Never);
        _userRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // An unknown e-mail, an account that is already verified and a code that is not six digits all answer like a wrong
    // code without touching any code's attempts: the check does not tell which e-mails have an account.
    [TestCase("UnknownEmail", "123456")]
    [TestCase("VerifiedAccount", "123456")]
    [TestCase("DeletedAccount", "123456")]
    [TestCase("UnverifiedAccount", "12345")]
    [TestCase("UnverifiedAccount", "abcdef")]
    [TestCase("UnverifiedAccount", "")]
    public async Task VerifyEmailAsync_NothingToVerify_AnswersLikeAWrongCode(string scenario, string code)
    {
        var user = scenario switch
        {
            "UnknownEmail" => null,
            "VerifiedAccount" => CreateUser(),
            "DeletedAccount" => CreateUnverifiedUser(),
            _ => CreateUnverifiedUser()
        };
        if (scenario == "DeletedAccount") user!.DeletedAt = Now.AddDays(-1);
        _userRepositoryMock.Setup(x => x.GetByEmailAsync("test@example.com", It.IsAny<CancellationToken>())).ReturnsAsync(user);

        var (response, error, statusCode) = await _authService.VerifyEmailAsync(new VerifyEmailRequest { Email = "test@example.com", Code = code, Password = "Password123" });

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(AuthService.WrongCodeMessage));
        _emailVerificationMock.Verify(x => x.CheckCodeAsync(It.IsAny<User>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _passwordHasherMock.Verify(x => x.VerifyAgainstDummyHash("Password123"), Times.Once, "the same BCrypt as a real check");
    }

    // D-059, pre-verification takeover: the password of the verification goes to the code check, which needs both.
    [Test]
    public async Task VerifyEmailAsync_PassesThePasswordToTheCodeCheck()
    {
        var user = CreateUnverifiedUser();
        _userRepositoryMock.Setup(x => x.GetByEmailAsync(user.Email, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        _emailVerificationMock.Setup(x => x.CheckCodeAsync(user, "123456", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(VerificationCodeCheck.Wrong);

        await _authService.VerifyEmailAsync(new VerifyEmailRequest { Email = user.Email, Code = "123456", Password = "Heslo-Majitele-1" });

        _emailVerificationMock.Verify(x => x.CheckCodeAsync(user, "123456", "Heslo-Majitele-1", It.IsAny<CancellationToken>()), Times.Once);
    }

    // „Poslat nový kód“ answers the same for every e-mail; only an account waiting for verification gets a code, inside a
    // transaction (the outbox e-mail and the code are written together).
    [TestCase("UnverifiedAccount", true)]
    [TestCase("VerifiedAccount", false)]
    [TestCase("UnknownEmail", false)]
    [TestCase("DeletedAccount", false)]
    public async Task ResendVerificationCodeAsync_AnswersTheSame_AndSendsOnlyToAnUnverifiedAccount(string scenario, bool sends)
    {
        var user = scenario switch
        {
            "UnknownEmail" => null,
            "VerifiedAccount" => CreateUser(),
            _ => CreateUnverifiedUser()
        };
        if (scenario == "DeletedAccount") user!.DeletedAt = Now.AddDays(-1);
        _userRepositoryMock.Setup(x => x.GetByEmailAsync("test@example.com", It.IsAny<CancellationToken>())).ReturnsAsync(user);

        var (response, error, statusCode) = await _authService.ResendVerificationCodeAsync(
            new ResendVerificationCodeRequest { Email = "test@example.com" });

        Assert.That(statusCode, Is.EqualTo(202));
        Assert.That(error, Is.Null);
        Assert.That(response!.Message, Is.EqualTo(AuthService.CodeResentMessage));
        _emailVerificationMock.Verify(x => x.TrySendCodeAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), sends ? Times.Once() : Times.Never());
        _unitOfWorkMock.Verify(x => x.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()),
            sends ? Times.Once() : Times.Never());
    }

    // ========== Login protection (LoginLockout) ==========

    private static User CreateLoginUser() => CreateUser(email: "locked@example.com");

    // I4a-auth: pokus se počítá pro dvojici (e-mail, síť klienta) a do stropu e-mailu, ne podle účtu, a zarezervuje
    // se ještě před ověřením hesla.
    [Test]
    public async Task LoginAsync_ReservesFailureForEmailAndNetworkBeforeVerifyingPassword()
    {
        var user = CreateLoginUser();
        var calls = new List<string>();
        _userRepositoryMock.Setup(x => x.GetByEmailAsync(user.Email, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _loginThrottleRepositoryMock.Setup(x => x.TryReserveFailureAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("reserve"))
            .ReturnsAsync(true);
        _passwordHasherMock.Setup(x => x.VerifyPassword("WrongPassword", "hashedpassword"))
            .Callback(() => calls.Add("verify"))
            .Returns(false);

        var (_, error, statusCode) = await _authService.LoginAsync(new LoginRequest { Email = user.Email, Password = "WrongPassword" }, TestClientNetwork);

        Assert.That(statusCode, Is.EqualTo(401));
        Assert.That(error, Is.EqualTo(InvalidCredentials));
        Assert.That(calls, Is.EqualTo(new[] { "reserve", "verify" }));
        _loginThrottleRepositoryMock.Verify(x => x.TryReserveFailureAsync(
            LoginLockout.AccountKey(user.Email), TestClientNetwork,
            It.Is<DateTime>(d => d.Kind == DateTimeKind.Utc && d == Now),
            It.IsAny<CancellationToken>()), Times.Once);
        _loginThrottleRepositoryMock.Verify(x => x.RecordSuccessAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // Regrese (security#12) a I4a-auth: neexistující e-mail jde stejnou cestou jako existující účet (rezervace pro
    // zadaný e-mail, jedno ověření BCryptem proti dummy hashi), takže ho počítadla omezují stejně a odpověď ani práce
    // serveru existenci účtu neprozradí.
    [Test]
    public async Task LoginAsync_UnknownEmail_ReservesFailureForThatEmailAndSpendsDummyVerification()
    {
        _userRepositoryMock.Setup(x => x.GetByEmailAsync("nobody@example.com", It.IsAny<CancellationToken>()))
            .ReturnsAsync((User?)null);

        var (response, error, statusCode) = await _authService.LoginAsync(
            new LoginRequest { Email = "nobody@example.com", Password = "Password123" }, TestClientNetwork);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(InvalidCredentials));
        Assert.That(statusCode, Is.EqualTo(401));
        _loginThrottleRepositoryMock.Verify(x => x.TryReserveFailureAsync(
            LoginLockout.AccountKey("nobody@example.com"), TestClientNetwork, It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Once);
        _passwordHasherMock.Verify(x => x.VerifyAgainstDummyHash("Password123"), Times.Once);
        _passwordHasherMock.Verify(x => x.VerifyPassword(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        _loginThrottleRepositoryMock.Verify(x => x.RecordSuccessAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // Zamčená síť nebo vyčerpaný strop účtu: ani správné heslo se neověří, odpověď je stejná jako u špatného hesla.
    [Test]
    public async Task LoginAsync_NoReservation_ReturnsGenericErrorWithoutCheckingPassword()
    {
        var user = CreateLoginUser();
        SetupLoginUser(user);
        _loginThrottleRepositoryMock.Setup(x => x.TryReserveFailureAsync(LoginLockout.AccountKey(user.Email), TestClientNetwork, It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var (response, error, statusCode) = await _authService.LoginAsync(new LoginRequest { Email = user.Email, Password = "Password123" }, TestClientNetwork);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(InvalidCredentials));
        Assert.That(statusCode, Is.EqualTo(401));
        _passwordHasherMock.Verify(x => x.VerifyPassword(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        _passwordHasherMock.Verify(x => x.VerifyAgainstDummyHash("Password123"), Times.Once);
        _jwtServiceMock.Verify(x => x.GenerateToken(It.IsAny<User>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<DateTime?>()), Times.Never);
        _loginThrottleRepositoryMock.Verify(x => x.RecordSuccessAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // The public demo: every visitor signs in to the same published accounts, so the counters of an attempt carry its network and the cap of
    // the account across all networks never binds; the reservation and the refund of a success use the same key.
    [Test]
    public async Task LoginAsync_OnTheDemo_KeysTheCountersByTheEmailAndTheNetwork()
    {
        _authService = CreateAuthService(allowMultipleOrganizers: false, demo: true);
        var user = CreateLoginUser();
        SetupLoginUser(user);
        _jwtServiceMock.Setup(x => x.GenerateToken(It.IsAny<User>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<DateTime?>()))
            .Returns("jwt");
        var key = LoginLockout.CounterKey(user.Email, TestClientNetwork, demo: true);

        var (_, _, statusCode) = await _authService.LoginAsync(new LoginRequest { Email = user.Email, Password = "Password123" }, TestClientNetwork);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(key, Is.Not.EqualTo(LoginLockout.AccountKey(user.Email)));
        _loginThrottleRepositoryMock.Verify(x => x.TryReserveFailureAsync(key, TestClientNetwork, It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Once);
        _loginThrottleRepositoryMock.Verify(x => x.RecordSuccessAsync(key, TestClientNetwork, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task LoginAsync_Success_RecordsSuccessForItsEmailAndNetworkOnly()
    {
        var user = CreateLoginUser();
        SetupLoginUser(user);
        _jwtServiceMock.Setup(x => x.GenerateToken(It.IsAny<User>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<DateTime?>()))
            .Returns("jwt");

        var (response, _, statusCode) = await _authService.LoginAsync(new LoginRequest { Email = user.Email, Password = "Password123" }, TestClientNetwork);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Token, Is.EqualTo("jwt"));
        _loginThrottleRepositoryMock.Verify(x => x.RecordSuccessAsync(LoginLockout.AccountKey(user.Email), TestClientNetwork, It.IsAny<CancellationToken>()), Times.Once);
        _loginThrottleRepositoryMock.Verify(x => x.ClearAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // Review P4-auth-extra: strop účtu dřív jen čekal (Task.Delay) a čekání dostal jen existující účet (časový oracle).
    // Žádná větev teď nečeká: s okamžitě dokončenými závislostmi doběhne přihlášení synchronně, vždy s právě jedním
    // ověřením BCryptem a stejnou odpovědí.
    [TestCase(true, true, false, TestName = "LoginAsync_ExistingAccountWrongPassword_CompletesWithoutWaitingAfterOneBcryptCheck")]
    [TestCase(false, true, false, TestName = "LoginAsync_UnknownEmail_CompletesWithoutWaitingAfterOneBcryptCheck")]
    [TestCase(true, false, true, TestName = "LoginAsync_ExistingAccountWithoutReservation_CompletesWithoutWaitingAfterOneBcryptCheck")]
    [TestCase(false, false, false, TestName = "LoginAsync_UnknownEmailWithoutReservation_CompletesWithoutWaitingAfterOneBcryptCheck")]
    public void LoginAsync_Refused_CompletesWithoutWaitingAfterOneBcryptCheck(bool accountExists, bool reserved, bool rightPassword)
    {
        var user = CreateLoginUser();
        var password = rightPassword ? "Password123" : "WrongPassword";
        _userRepositoryMock.Setup(x => x.GetByEmailAsync(user.Email, It.IsAny<CancellationToken>()))
            .ReturnsAsync(accountExists ? user : null);
        _loginThrottleRepositoryMock.Setup(x => x.TryReserveFailureAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(reserved);
        _passwordHasherMock.Setup(x => x.VerifyPassword("Password123", "hashedpassword")).Returns(true);
        _passwordHasherMock.Setup(x => x.VerifyPassword("WrongPassword", "hashedpassword")).Returns(false);

        // Čas se neposouvá: bez čekání musí přihlášení doběhnout hned.
        var login = _authService.LoginAsync(new LoginRequest { Email = user.Email, Password = password }, TestClientNetwork);

        Assert.That(login.IsCompleted, Is.True, "přihlášení nečeká");
        var (response, error, statusCode) = login.Result;
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(InvalidCredentials));
        Assert.That(statusCode, Is.EqualTo(401));
        var bcryptChecks = _passwordHasherMock.Invocations.Count(i =>
            i.Method.Name is nameof(IPasswordHasher.VerifyPassword) or nameof(IPasswordHasher.VerifyAgainstDummyHash));
        Assert.That(bcryptChecks, Is.EqualTo(1));
    }

    // ========== ForgotPasswordAsync ==========

    private (Func<PasswordResetToken?> StoredToken, Func<EmailMessage?> SentEmail) SetupForgotPassword(User user)
    {
        _userRepositoryMock.Setup(x => x.GetByEmailAsync(user.Email, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        PasswordResetToken? stored = null;
        EmailMessage? sent = null;
        _passwordResetTokenRepositoryMock.Setup(x => x.AddAsync(It.IsAny<PasswordResetToken>(), It.IsAny<CancellationToken>()))
            .Callback<PasswordResetToken, CancellationToken>((t, _) => stored = t)
            .ReturnsAsync((PasswordResetToken t, CancellationToken _) => t);
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => sent = m)
            .ReturnsAsync(true);
        return (() => stored, () => sent);
    }

    // Only the SHA-256 hash of the e-mailed token is stored (no BCrypt: security#5); the link points to the frontend's
    // /auth/reset-password page with the token in the fragment, which the browser never sends to a server (B-155). With no
    // custom template the fallback subject and body go out.
    [Test]
    public async Task ForgotPasswordAsync_ExistingUser_StoresHashedTokenForADayAndEmailsTheLink()
    {
        var user = CreateUser();
        var (storedToken, sentEmail) = SetupForgotPassword(user);

        await _authService.ForgotPasswordAsync(new ForgotPasswordRequest { Email = "test@example.com" });

        var email = sentEmail();
        var token = storedToken();
        Assert.That(email, Is.Not.Null);
        Assert.That(token, Is.Not.Null);
        var rawToken = System.Text.RegularExpressions.Regex.Match(email!.Body, @"token=(\S+)$").Groups[1].Value;
        var resetLink = $"http://localhost:5081/auth/reset-password#token={rawToken}";
        Assert.Multiple(() =>
        {
            Assert.That(token!.UserId, Is.EqualTo(user.Id));
            Assert.That(token.Token, Is.EqualTo(Sha256(rawToken)));
            Assert.That(token.Token, Is.Not.EqualTo(rawToken));
            Assert.That(token.UsedAt, Is.Null);
            Assert.That(token.CreatedAt, Is.EqualTo(Now));
            Assert.That(token.ExpiresAt, Is.EqualTo(Now.AddHours(24)));

            Assert.That(email.To, Is.EqualTo("test@example.com"));
            Assert.That(email.ToName, Is.EqualTo("test@example.com"));
            Assert.That(email.TemplateCode, Is.EqualTo("password-reset"));
            Assert.That(email.Priority, Is.EqualTo(1));
            Assert.That(email.Subject, Is.EqualTo("Žádost o reset hesla"));
            Assert.That(email.Body, Is.EqualTo($"Požádali jste o reset hesla. Pro nastavení nového hesla použijte tento odkaz: {resetLink}"));
        });
        _emailTemplateRendererMock.Verify(x => x.RenderAsync("password-reset", Guid.Empty,
            It.Is<Dictionary<string, string>>(v => v["resetLink"] == resetLink && v["email"] == "test@example.com"),
            It.IsAny<CancellationToken>()), Times.Once);
        _passwordResetTokenRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _passwordHasherMock.Verify(x => x.HashPassword(It.IsAny<string>()), Times.Never);
    }

    // Regrese (I7a-backend#7): každá nová žádost zneplatnila starší odkazy, takže kdokoli, kdo zná e-mail oběti, mohl
    // opakovanými žádostmi rušit její právě doručený odkaz. Nová žádost starší platné tokeny ponechá.
    [Test]
    public async Task ForgotPasswordAsync_ExistingUser_AddsTokenAndKeepsOlderTokensValid()
    {
        var user = CreateUser();
        var oldToken1 = new PasswordResetToken { Id = Guid.NewGuid(), UserId = user.Id, Token = "old-1", ExpiresAt = Now.AddHours(12), CreatedAt = Now.AddHours(-12) };
        var oldToken2 = new PasswordResetToken { Id = Guid.NewGuid(), UserId = user.Id, Token = "old-2", ExpiresAt = Now.AddHours(6), CreatedAt = Now.AddHours(-18) };
        _passwordResetTokenRepositoryMock.Setup(x => x.GetActiveTokensByUserIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<PasswordResetToken> { oldToken1, oldToken2 });
        SetupForgotPassword(user);

        await _authService.ForgotPasswordAsync(new ForgotPasswordRequest { Email = "test@example.com" });

        Assert.That(oldToken1.UsedAt, Is.Null);
        Assert.That(oldToken2.UsedAt, Is.Null);
        _passwordResetTokenRepositoryMock.Verify(
            x => x.AddAsync(It.Is<PasswordResetToken>(t => t.UserId == user.Id && t.UsedAt == null), It.IsAny<CancellationToken>()), Times.Once);
        _passwordResetTokenRepositoryMock.Verify(
            x => x.GetActiveTokensByUserIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task ForgotPasswordAsync_NonExistentEmail_CreatesNoTokenAndSendsNothing()
    {
        _userRepositoryMock.Setup(x => x.GetByEmailAsync("nonexistent@example.com", It.IsAny<CancellationToken>()))
            .ReturnsAsync((User?)null);

        await _authService.ForgotPasswordAsync(new ForgotPasswordRequest { Email = "nonexistent@example.com" });

        _passwordResetTokenRepositoryMock.Verify(x => x.AddAsync(It.IsAny<PasswordResetToken>(), It.IsAny<CancellationToken>()), Times.Never);
        _passwordResetTokenRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _emailQueueServiceMock.Verify(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task ForgotPasswordAsync_CustomTemplate_SendsTheRenderedEmail()
    {
        var user = CreateUser();
        var (_, sentEmail) = SetupForgotPassword(user);
        _emailTemplateRendererMock.Setup(x => x.RenderAsync("password-reset", Guid.Empty, It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new RenderedEmailResponse { Subject = "Rendered Subject", Body = "Rendered Body" }, null, 200));

        await _authService.ForgotPasswordAsync(new ForgotPasswordRequest { Email = "test@example.com" });

        Assert.That(sentEmail()!.Subject, Is.EqualTo("Rendered Subject"));
        Assert.That(sentEmail()!.Body, Is.EqualTo("Rendered Body"));
    }

    // Regrese (security#2, gdpr-email#1): token byl standardní Base64 ('+', '/', '=') vložený do URL bez
    // enkódování; Blazor [SupplyParameterFromQuery] dekóduje '+' jako mezeru, takže ~48 % odkazů nefungovalo.
    // Token v odkazu musí obsahovat jen znaky, které se v adrese nemění (Base64Url bez paddingu).
    [Test]
    public async Task ForgotPasswordAsync_ResetLinkToken_ContainsOnlyUrlSafeCharacters()
    {
        var user = CreateUser();
        SetupForgotPassword(user);
        var bodies = new List<string>();
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => bodies.Add(m.Body))
            .ReturnsAsync(true);

        // 50 tokenů: u standardního Base64 má '+' nebo '/' ~74 % tokenů, náhodný průchod je vyloučen.
        for (var i = 0; i < 50; i++)
        {
            await _authService.ForgotPasswordAsync(new ForgotPasswordRequest { Email = user.Email });
        }

        Assert.That(bodies, Has.Count.EqualTo(50));
        foreach (var body in bodies)
        {
            var match = System.Text.RegularExpressions.Regex.Match(body, @"/auth/reset-password#token=(\S*)");
            Assert.That(match.Success, Is.True, body);
            Assert.That(match.Groups[1].Value, Does.Match("^[A-Za-z0-9_-]{43}$"));
        }
    }

    // ========== ResetPasswordAsync ==========

    private static PasswordResetToken CreateActiveToken(Guid userId) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        Token = "hashed-reset-token",
        ExpiresAt = Now.AddHours(12),
        CreatedAt = Now.AddHours(-12)
    };

    private void SetupValidReset(User user, PasswordResetToken token)
    {
        _passwordResetTokenRepositoryMock.Setup(x => x.GetActiveByTokenHashAsync(Sha256("raw-token"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(token);
        _passwordHasherMock.Setup(x => x.ValidatePasswordRequirements("NewPassword123"))
            .Returns(true);
        _passwordHasherMock.Setup(x => x.HashPassword("NewPassword123"))
            .Returns("new-hashed-password");
        _userRepositoryMock.Setup(x => x.GetByIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
    }

    // Regrese (security#5, gdpr-email#10): token se hledá jediným dotazem podle SHA-256 hashe, bez BCryptu.
    // I7a-backend#7: úspěšný reset zneplatní všechny aktivní odkazy účtu (i ty z pozdějších žádostí).
    // Regrese (security#6): reset odvolá všechny refresh tokeny, ukradená session ho nepřežije.
    // Zneplatnění odkazů i odvolání sessions se ukládá spolu s novým heslem.
    [Test]
    public async Task ResetPasswordAsync_ValidToken_SetsPasswordAndInvalidatesEveryLinkAndSession()
    {
        var user = CreateTestUser();
        var stampBefore = user.SecurityStamp;
        var token = CreateActiveToken(user.Id);
        var olderToken = CreateActiveToken(user.Id);
        var newerToken = CreateActiveToken(user.Id);
        var sessions = new List<RefreshToken> { CreateRefreshToken(user.Id), CreateRefreshToken(user.Id) };
        SetupValidReset(user, token);
        _passwordResetTokenRepositoryMock.Setup(x => x.GetActiveTokensByUserIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<PasswordResetToken> { olderToken, token, newerToken });
        _refreshTokenRepositoryMock.Setup(x => x.GetActiveTokensByUserIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(sessions);
        var revokedAtUserSave = false;
        _userRepositoryMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => revokedAtUserSave = user.PasswordHash == "new-hashed-password" && sessions.All(t => t.RevokedAt == Now))
            .Returns(Task.CompletedTask);
        var linksInvalidatedAtTokenSave = false;
        _passwordResetTokenRepositoryMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => linksInvalidatedAtTokenSave = new[] { olderToken, token, newerToken }.All(t => t.UsedAt == Now))
            .Returns(Task.CompletedTask);
        _apiKeysMock.Setup(x => x.CountWorkingAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(2);

        var (response, error, statusCode) = await _authService.ResetPasswordAsync(
            new ResetPasswordRequest { Token = "raw-token", NewPassword = "NewPassword123" }, TestClientNetwork);

        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.WorkingApiKeys, Is.EqualTo(2), "the keys of the REST API stay, the answer says so");
        Assert.That(user.PasswordHash, Is.EqualTo("new-hashed-password"));
        Assert.That(user.UpdatedAt, Is.EqualTo(Now));
        Assert.That(user.SecurityStamp, Is.Not.EqualTo(stampBefore), "the new stamp invalidates the access tokens issued so far");
        Assert.That(revokedAtUserSave, Is.True, "nové heslo a odvolání sessions se ukládají spolu");
        Assert.That(linksInvalidatedAtTokenSave, Is.True, "všechny odkazy účtu jsou při uložení zneplatněné");
        _passwordResetTokenRepositoryMock.Verify(x => x.GetActiveByTokenHashAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        _passwordHasherMock.Verify(x => x.VerifyPassword(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        _userRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _passwordResetTokenRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // D-059: the reset link came to the account's mailbox, so a reset verifies an unverified e-mail (an address someone
    // else registered goes back to its owner with the owner's password); an earlier verification keeps its time.
    [TestCase(false)]
    [TestCase(true)]
    public async Task ResetPasswordAsync_VerifiesTheEmailOfAnUnverifiedAccount(bool alreadyVerified)
    {
        var user = CreateTestUser();
        var verifiedBefore = Now.AddDays(-3);
        user.EmailVerifiedAt = alreadyVerified ? verifiedBefore : null;
        SetupValidReset(user, CreateActiveToken(user.Id));

        var (_, error, statusCode) = await _authService.ResetPasswordAsync(
            new ResetPasswordRequest { Token = "raw-token", NewPassword = "NewPassword123" }, TestClientNetwork);

        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(user.EmailVerifiedAt, Is.EqualTo(alreadyVerified ? verifiedBefore : Now));
    }

    // Whoever holds the mailbox holds the account: the reset takes the Google links and the passkeys away in the same save as the new password, and an
    // account Google made has a password from now on.
    [Test]
    public async Task ResetPasswordAsync_RemovesTheGoogleLinksAndThePasskeys_AndTheAccountHasAPassword()
    {
        var user = CreateTestUser();
        user.HasPassword = false;
        SetupValidReset(user, CreateActiveToken(user.Id));
        var linksRemoved = false;
        var passkeysRemoved = false;
        _userRepositoryMock.Setup(x => x.RemoveExternalLoginsAsync(user.Id, It.IsAny<CancellationToken>()))
            .Callback(() => linksRemoved = true)
            .Returns(Task.CompletedTask);
        _userRepositoryMock.Setup(x => x.RemovePasskeysAsync(user.Id, It.IsAny<CancellationToken>()))
            .Callback(() => passkeysRemoved = true)
            .Returns(Task.CompletedTask);
        var removedWhenSaved = false;
        _userRepositoryMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => removedWhenSaved = linksRemoved && passkeysRemoved && user.HasPassword)
            .Returns(Task.CompletedTask);

        var (_, error, statusCode) = await _authService.ResetPasswordAsync(
            new ResetPasswordRequest { Token = "raw-token", NewPassword = "NewPassword123" }, TestClientNetwork);

        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(user.HasPassword, Is.True);
        Assert.That(removedWhenSaved, Is.True, "the links and the passkeys go in the save of the new password");
    }

    // P4-auth-extra / I4a-auth: reset hesla z e-mailu smaže počítadla neúspěšných přihlášení e-mailu účtu (zámky všech
    // sítí i strop účtu) a síť, ze které reset proběhl, vyjme ze stropu účtu (review I4a-auth#1: pokračující útok by
    // smazaný strop hned znovu naplnil). Klíč je normalizovaný e-mail: smažou se i pokusy zadané jinou velikostí písmen.
    // Obojí až po uložení nového hesla; výjimka platí od aktuálního času služby.
    [Test]
    public async Task ResetPasswordAsync_ClearsLoginCountersAndGrantsTheResetNetworkAfterSavingPassword()
    {
        var user = CreateTestUser();
        user.Email = "Rodic.Novak@Example.com";
        SetupValidReset(user, CreateActiveToken(user.Id));
        var calls = new List<string>();
        _userRepositoryMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("save-password"))
            .Returns(Task.CompletedTask);
        _loginThrottleRepositoryMock.Setup(x => x.ClearAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, CancellationToken>((key, _) => calls.Add(key == LoginLockout.AccountKey("rodic.novak@example.com") ? "clear-email" : "clear-other"))
            .Returns(Task.CompletedTask);
        _loginThrottleRepositoryMock.Setup(x => x.GrantAfterResetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, DateTime, CancellationToken>((key, network, now, _) =>
                calls.Add($"grant:{(key == LoginLockout.AccountKey("rodic.novak@example.com") ? "email" : "other")}:{network}:{now:O}"))
            .Returns(Task.CompletedTask);

        var (_, error, statusCode) = await _authService.ResetPasswordAsync(
            new ResetPasswordRequest { Token = "raw-token", NewPassword = "NewPassword123" }, "198.51.100.7");

        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(calls, Is.EqualTo(new[] { "save-password", "clear-email", "grant:email:198.51.100.7:2026-10-21T08:30:00.0000000Z" }));
    }

    // An unknown token (also an existing token looked up under a different hash), a weak password and a token whose
    // account is gone change nothing: no password, no link, no session, no login counters.
    [TestCase("UnknownToken", InvalidResetToken)]
    [TestCase("TokenOfDeletedAccount", InvalidResetToken)]
    [TestCase("WeakPassword", WeakPassword)]
    public async Task ResetPasswordAsync_Rejected_Returns400AndChangesNothing(string scenario, string expectedError)
    {
        var user = CreateTestUser();
        var token = CreateActiveToken(user.Id);
        SetupValidReset(user, token);
        var newPassword = "NewPassword123";
        switch (scenario)
        {
            case "UnknownToken":
                // Aktivní token existuje, ale s jiným hashem, než má token z požadavku.
                _passwordResetTokenRepositoryMock.Setup(x => x.GetActiveByTokenHashAsync(Sha256("raw-token"), It.IsAny<CancellationToken>()))
                    .ReturnsAsync((PasswordResetToken?)null);
                _passwordResetTokenRepositoryMock.Setup(x => x.GetActiveByTokenHashAsync(token.Token, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(token);
                break;
            case "TokenOfDeletedAccount":
                _userRepositoryMock.Setup(x => x.GetByIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync((User?)null);
                break;
            case "WeakPassword":
                newPassword = "short";
                _passwordHasherMock.Setup(x => x.ValidatePasswordRequirements("short")).Returns(false);
                break;
        }

        var (response, error, statusCode) = await _authService.ResetPasswordAsync(
            new ResetPasswordRequest { Token = "raw-token", NewPassword = newPassword }, TestClientNetwork);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(user.PasswordHash, Is.EqualTo("old-hashed-password"));
        Assert.That(token.UsedAt, Is.Null);
        _passwordHasherMock.Verify(x => x.HashPassword(It.IsAny<string>()), Times.Never);
        _userRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _passwordResetTokenRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _passwordResetTokenRepositoryMock.Verify(x => x.GetActiveTokensByUserIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _refreshTokenRepositoryMock.Verify(x => x.GetActiveTokensByUserIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _loginThrottleRepositoryMock.Verify(x => x.ClearAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _loginThrottleRepositoryMock.Verify(x => x.GrantAfterResetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static User CreateTestUser() => CreateUser(passwordHash: "old-hashed-password");

    // ========== IsPasswordResetTokenValidAsync (B-030) ==========

    // The reset page checks the link when it opens: valid exactly when the reset would accept the token, and the check
    // changes nothing (the token stays usable for the reset).
    [Test]
    public async Task IsPasswordResetTokenValidAsync_ActiveTokenOfAnExistingAccount_IsValidAndChangesNothing()
    {
        var user = CreateTestUser();
        var token = CreateActiveToken(user.Id);
        SetupValidReset(user, token);

        var isValid = await _authService.IsPasswordResetTokenValidAsync("raw-token");

        Assert.That(isValid, Is.True);
        Assert.That(token.UsedAt, Is.Null);
        _passwordResetTokenRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _userRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // Unknown, used or expired (the repository returns only active tokens) and a token whose account is gone are the same
    // "invalid", as for the reset itself.
    [TestCase("UnknownToken")]
    [TestCase("TokenOfDeletedAccount")]
    [TestCase("Empty")]
    public async Task IsPasswordResetTokenValidAsync_TokenTheResetWouldRefuse_IsInvalid(string scenario)
    {
        var user = CreateTestUser();
        SetupValidReset(user, CreateActiveToken(user.Id));
        var rawToken = "raw-token";
        switch (scenario)
        {
            case "UnknownToken":
                _passwordResetTokenRepositoryMock.Setup(x => x.GetActiveByTokenHashAsync(Sha256("raw-token"), It.IsAny<CancellationToken>()))
                    .ReturnsAsync((PasswordResetToken?)null);
                break;
            case "TokenOfDeletedAccount":
                _userRepositoryMock.Setup(x => x.GetByIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync((User?)null);
                break;
            case "Empty":
                rawToken = " ";
                break;
        }

        var isValid = await _authService.IsPasswordResetTokenValidAsync(rawToken);

        Assert.That(isValid, Is.False);
        if (scenario == "Empty")
            _passwordResetTokenRepositoryMock.Verify(x => x.GetActiveByTokenHashAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ========== GetCurrentUserAsync ==========

    [TestCase(UserRole.Parent, false)]
    [TestCase(UserRole.Admin, false)]
    [TestCase(UserRole.Organizer, true)]
    public async Task GetCurrentUserAsync_ExistingUser_ReturnsProfileWithOrganizerWhenPresent(UserRole role, bool hasOrganizer)
    {
        var user = CreateUser(role, "user@example.com");
        var organizer = hasOrganizer ? new Organizer { Id = Guid.NewGuid(), UserId = user.Id, OrganizationName = "Test Camp Org" } : null;
        _userRepositoryMock.Setup(x => x.GetByIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _organizerRepositoryMock.Setup(x => x.GetByUserIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(organizer);

        var (response, error, statusCode) = await _authService.GetCurrentUserAsync(user.Id);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.Multiple(() =>
        {
            Assert.That(response!.UserId, Is.EqualTo(user.Id));
            Assert.That(response.Email, Is.EqualTo("user@example.com"));
            Assert.That(response.Role, Is.EqualTo(role));
            Assert.That(response.OrganizerId, Is.EqualTo(organizer?.Id));
            Assert.That(response.OrganizerName, Is.EqualTo(organizer?.OrganizationName));
        });
    }

    // D-092: after a reload the menu is named from here.
    [Test]
    public async Task GetCurrentUserAsync_Organizer_ReturnsTheTypesOfHisOwnEvents()
    {
        var user = CreateUser(UserRole.Organizer, "user@example.com");
        var organizer = new Organizer { Id = Guid.NewGuid(), UserId = user.Id, OrganizationName = "Test Camp Org" };
        _userRepositoryMock.Setup(x => x.GetByIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        _organizerRepositoryMock.Setup(x => x.GetByUserIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(organizer);
        _campRepositoryMock.Setup(x => x.GetEventTypesAsync(organizer.Id, It.IsAny<CancellationToken>())).ReturnsAsync([EventType.Training]);

        var (response, _, _) = await _authService.GetCurrentUserAsync(user.Id);

        Assert.That(response!.EventTypes, Is.EqualTo(new[] { EventType.Training }));
    }

    [Test]
    public async Task GetCurrentUserAsync_Admin_ReturnsTheTypesOfTheWholePlatform()
    {
        var user = CreateUser(UserRole.Admin, "user@example.com");
        _userRepositoryMock.Setup(x => x.GetByIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        _campRepositoryMock.Setup(x => x.GetEventTypesAsync(null, It.IsAny<CancellationToken>()))
            .ReturnsAsync([EventType.Camp, EventType.Other]);

        var (response, _, _) = await _authService.GetCurrentUserAsync(user.Id);

        Assert.That(response!.EventTypes, Is.EquivalentTo(new[] { EventType.Camp, EventType.Other }));
    }

    [Test]
    public async Task GetCurrentUserAsync_Parent_HasNoEventTypes()
    {
        var user = CreateUser(UserRole.Parent, "user@example.com");
        _userRepositoryMock.Setup(x => x.GetByIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(user);

        var (response, _, _) = await _authService.GetCurrentUserAsync(user.Id);

        Assert.That(response!.EventTypes, Is.Null);
    }

    [Test]
    public async Task GetCurrentUserAsync_NonExistentUser_Returns404()
    {
        var userId = Guid.NewGuid();
        _userRepositoryMock.Setup(x => x.GetByIdAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((User?)null);

        var (response, error, statusCode) = await _authService.GetCurrentUserAsync(userId);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Uživatel nenalezen."));
        Assert.That(statusCode, Is.EqualTo(404));
    }

    // ========== RefreshTokenAsync ==========

    private RefreshToken SetupStoredRefreshToken(
        string rawToken, User? user, DateTime expiresAt, DateTime? revokedAt = null, DateTime? sessionExpiresAt = null)
    {
        var stored = new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = user?.Id ?? Guid.NewGuid(),
            TokenHash = Sha256(rawToken),
            ExpiresAt = expiresAt,
            CreatedAt = Now.AddDays(-6),
            RevokedAt = revokedAt,
            FamilyId = Guid.NewGuid(),
            SessionExpiresAt = sessionExpiresAt ?? Now.AddDays(24),
            User = user!
        };
        _refreshTokenRepositoryMock.Setup(x => x.GetByTokenHashAsync(Sha256(rawToken), It.IsAny<CancellationToken>()))
            .ReturnsAsync(stored);
        return stored;
    }

    [Test]
    public async Task RefreshTokenAsync_RotationCommittedAfterAccessChanged_CannotRestoreTheSession()
    {
        var user = CreateUser();
        var stored = SetupStoredRefreshToken("racing-token", user, Now.AddDays(1));
        stored.UserSecurityStamp = Guid.NewGuid();
        var result = await _authService.RefreshTokenAsync(new RefreshTokenRequest { RefreshToken = "racing-token" });
        Assert.That(result.StatusCode, Is.EqualTo(401));
        _refreshTokenRepositoryMock.Verify(x => x.AddAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // A refresh proves only that the refresh token is held, not that the password was entered just now: the new access token carries no auth_time,
    // so a stolen session cannot approve an AI application by refreshing itself (D-119).
    [Test]
    public async Task RefreshTokenAsync_CarriesNoMomentOfSignInIntoTheNewAccessToken()
    {
        var user = CreateUser();
        SetupStoredRefreshToken("valid-token", user, Now.AddDays(1));

        await _authService.RefreshTokenAsync(new RefreshTokenRequest { RefreshToken = "valid-token" });

        _jwtServiceMock.Verify(x => x.GenerateToken(user, It.IsAny<Guid?>(), It.IsAny<string?>(), null), Times.Once);
        _jwtServiceMock.Verify(x => x.GenerateToken(It.IsAny<User>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.Is<DateTime?>(t => t != null)), Times.Never);
    }

    // The token is still valid one second before it expires; the old token is revoked at the server instant and a new,
    // differently hashed token is issued for another 7 days.
    [Test]
    public async Task RefreshTokenAsync_TokenValidForOneMoreSecond_RotatesToANewlyHashedToken()
    {
        var user = CreateUser();
        var storedToken = SetupStoredRefreshToken("valid-token", user, Now.AddSeconds(1));
        _jwtServiceMock.Setup(x => x.GenerateToken(user, null, null, It.IsAny<DateTime?>()))
            .Returns("new-jwt-token");
        RefreshToken? issued = null;
        _refreshTokenRepositoryMock.Setup(x => x.AddAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()))
            .Callback<RefreshToken, CancellationToken>((t, _) => issued = t);

        var (response, error, statusCode) = await _authService.RefreshTokenAsync(new RefreshTokenRequest { RefreshToken = "valid-token" });

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.Token, Is.EqualTo("new-jwt-token"));
            Assert.That(response.UserId, Is.EqualTo(user.Id));
            Assert.That(response.Email, Is.EqualTo("test@example.com"));
            Assert.That(response.Role, Is.EqualTo(UserRole.Parent));
            Assert.That(issued!.UserId, Is.EqualTo(user.Id));
            Assert.That(issued.UserSecurityStamp, Is.EqualTo(user.SecurityStamp));
            Assert.That(issued.RevokedAt, Is.Null);
            Assert.That(issued.ExpiresAt, Is.EqualTo(Now.AddDays(7)));
            Assert.That(issued.FamilyId, Is.EqualTo(storedToken.FamilyId), "the session continues");
            Assert.That(issued.SessionExpiresAt, Is.EqualTo(storedToken.SessionExpiresAt), "rotation does not move the session end");
            Assert.That(issued.TokenHash, Is.EqualTo(Sha256(response.RefreshToken)));
            Assert.That(issued.TokenHash, Is.Not.EqualTo(response.RefreshToken));
            Assert.That(issued.TokenHash, Is.Not.EqualTo(storedToken.TokenHash));
        });
        // The old token is revoked by the conditional UPDATE at the server instant, in the transaction that stores the new one
        _refreshTokenRepositoryMock.Verify(x => x.TryRevokeAsync(storedToken.Id, Now, It.IsAny<CancellationToken>()), Times.Once);
        _refreshTokenRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _refreshTokenRepositoryMock.Verify(x => x.RevokeFamilyAsync(It.IsAny<Guid>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // Absolute session lifetime: the rotated token lives for another 7 days, but never past the end of the session.
    [TestCase(2, 2, "the session ends sooner than a full token lifetime")]
    [TestCase(20, 7, "the session outlives a full token lifetime")]
    public async Task RefreshTokenAsync_NewTokenNeverOutlivesTheSession(int sessionEndsInDays, int expectedLifetimeDays, string reason)
    {
        var user = CreateUser();
        SetupStoredRefreshToken("valid-token", user, Now.AddDays(1), sessionExpiresAt: Now.AddDays(sessionEndsInDays));
        RefreshToken? issued = null;
        _refreshTokenRepositoryMock.Setup(x => x.AddAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()))
            .Callback<RefreshToken, CancellationToken>((t, _) => issued = t);

        var (_, _, statusCode) = await _authService.RefreshTokenAsync(new RefreshTokenRequest { RefreshToken = "valid-token" });

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(issued!.ExpiresAt, Is.EqualTo(Now.AddDays(expectedLifetimeDays)), reason);
        Assert.That(issued.SessionExpiresAt, Is.EqualTo(Now.AddDays(sessionEndsInDays)));
    }

    // Reuse detection: a revoked token is presented again, so the session it belonged to is cut off and the event
    // is logged as a warning (without the token itself).
    [Test]
    public async Task RefreshTokenAsync_RevokedTokenPresentedAgain_RevokesTheWholeSessionAndLogsAWarning()
    {
        var user = CreateUser();
        var stored = SetupStoredRefreshToken("stolen-token", user, Now.AddDays(7), revokedAt: Now.AddMinutes(-5));
        _refreshTokenRepositoryMock.Setup(x => x.RevokeFamilyAsync(stored.FamilyId, Now, It.IsAny<CancellationToken>()))
            .ReturnsAsync(2);

        var (response, error, statusCode) = await _authService.RefreshTokenAsync(new RefreshTokenRequest { RefreshToken = "stolen-token" });

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(InvalidRefreshToken));
        Assert.That(statusCode, Is.EqualTo(401));
        _refreshTokenRepositoryMock.Verify(x => x.RevokeFamilyAsync(stored.FamilyId, Now, It.IsAny<CancellationToken>()), Times.Once);
        var warning = _logger.At(LogLevel.Warning).Single();
        Assert.Multiple(() =>
        {
            Assert.That(warning.Message, Does.Contain("reuse"));
            Assert.That(warning.Properties["UserId"], Is.EqualTo(user.Id));
            Assert.That(warning.Properties["SessionId"], Is.EqualTo(stored.FamilyId));
            Assert.That(warning.Properties["RevokedCount"], Is.EqualTo(2));
            Assert.That(warning.Message, Does.Not.Contain("stolen-token"));
        });
    }

    // Two requests with the same still-active token: the conditional UPDATE lets only one revoke it. The loser gets
    // nothing, is treated as reuse (the session is cut off) and nothing is stored.
    [Test]
    public async Task RefreshTokenAsync_LosesTheConditionalRevoke_IsReuseAndIssuesNothing()
    {
        var user = CreateUser();
        var stored = SetupStoredRefreshToken("valid-token", user, Now.AddDays(7));
        _refreshTokenRepositoryMock.Setup(x => x.TryRevokeAsync(stored.Id, It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var (response, error, statusCode) = await _authService.RefreshTokenAsync(new RefreshTokenRequest { RefreshToken = "valid-token" });

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(InvalidRefreshToken));
        Assert.That(statusCode, Is.EqualTo(401));
        _refreshTokenRepositoryMock.Verify(x => x.RevokeFamilyAsync(stored.FamilyId, Now, It.IsAny<CancellationToken>()), Times.Once);
        _refreshTokenRepositoryMock.Verify(x => x.AddAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()), Times.Never);
        _refreshTokenRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        Assert.That(_logger.At(LogLevel.Warning), Has.Exactly(1).Items);
    }

    // "TokenOfDeletedAccount": the stored token's user is gone (deleted or anonymized account).
    [TestCase("UnknownToken")]
    [TestCase("RevokedToken")]
    [TestCase("ExpiredYesterday")]
    [TestCase("ExpiresExactlyNow")]
    [TestCase("TokenOfDeletedAccount")]
    public async Task RefreshTokenAsync_UnusableToken_Returns401AndIssuesNothing(string scenario)
    {
        var user = CreateUser();
        RefreshToken? stored = scenario switch
        {
            "UnknownToken" => null,
            "RevokedToken" => SetupStoredRefreshToken("the-token", user, Now.AddDays(7), revokedAt: Now.AddMinutes(-5)),
            "ExpiredYesterday" => SetupStoredRefreshToken("the-token", user, Now.AddDays(-1)),
            "ExpiresExactlyNow" => SetupStoredRefreshToken("the-token", user, Now),
            "TokenOfDeletedAccount" => SetupStoredRefreshToken("the-token", null, Now.AddDays(7)),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario), scenario, null)
        };
        var revokedBefore = stored?.RevokedAt;

        var (response, error, statusCode) = await _authService.RefreshTokenAsync(new RefreshTokenRequest { RefreshToken = "the-token" });

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(InvalidRefreshToken));
        Assert.That(statusCode, Is.EqualTo(401));
        Assert.That(stored?.RevokedAt, Is.EqualTo(revokedBefore));
        _refreshTokenRepositoryMock.Verify(x => x.AddAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()), Times.Never);
        _refreshTokenRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _refreshTokenRepositoryMock.Verify(x => x.TryRevokeAsync(It.IsAny<Guid>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Never);
        _jwtServiceMock.Verify(x => x.GenerateToken(It.IsAny<User>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<DateTime?>()), Times.Never);
        // Only a revoked token is reuse; an unknown or merely expired one cuts nothing off
        _refreshTokenRepositoryMock.Verify(x => x.RevokeFamilyAsync(It.IsAny<Guid>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()),
            scenario == "RevokedToken" ? Times.Once() : Times.Never());
    }

    [Test]
    public async Task RefreshTokenAsync_OrganizerUser_ReturnsOrganizerIdAndName()
    {
        var user = CreateUser(UserRole.Organizer, "organizer@example.com");
        var organizer = new Organizer { Id = Guid.NewGuid(), UserId = user.Id, OrganizationName = "Test Org" };
        SetupStoredRefreshToken("valid-token", user, Now.AddDays(7));
        _organizerRepositoryMock.Setup(x => x.GetByUserIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(organizer);

        var (response, _, statusCode) = await _authService.RefreshTokenAsync(new RefreshTokenRequest { RefreshToken = "valid-token" });

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.OrganizerId, Is.EqualTo(organizer.Id));
        Assert.That(response.FullName, Is.EqualTo("Test Org"));
    }

    // A rotated session keeps the menu in step with the events the organizer has now.
    [Test]
    public async Task RefreshTokenAsync_OrganizerUser_ReturnsTheTypesOfHisOwnEvents()
    {
        var user = CreateUser(UserRole.Organizer, "organizer@example.com");
        var organizer = new Organizer { Id = Guid.NewGuid(), UserId = user.Id, OrganizationName = "Test Org" };
        SetupStoredRefreshToken("valid-token", user, Now.AddDays(7));
        _organizerRepositoryMock.Setup(x => x.GetByUserIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(organizer);
        _campRepositoryMock.Setup(x => x.GetEventTypesAsync(organizer.Id, It.IsAny<CancellationToken>())).ReturnsAsync([EventType.Other]);

        var (response, _, _) = await _authService.RefreshTokenAsync(new RefreshTokenRequest { RefreshToken = "valid-token" });

        Assert.That(response!.EventTypes, Is.EqualTo(new[] { EventType.Other }));
    }

    // ========== RevokeTokenAsync ==========

    [Test]
    public async Task RevokeTokenAsync_ValidToken_RevokesAtTheClockAndSaves()
    {
        var storedToken = SetupStoredRefreshToken("valid-token", CreateUser(), Now.AddDays(7));

        var (error, statusCode) = await _authService.RevokeTokenAsync(new RevokeTokenRequest { RefreshToken = "valid-token" });

        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(storedToken.RevokedAt, Is.EqualTo(Now));
        _refreshTokenRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestCase(false, "Neplatný refresh token.")]
    [TestCase(true, "Token byl již odvolán.")]
    public async Task RevokeTokenAsync_UnknownOrAlreadyRevoked_Returns400AndSavesNothing(bool exists, string expectedError)
    {
        var revokedAt = Now.AddMinutes(-5);
        var storedToken = exists ? SetupStoredRefreshToken("the-token", CreateUser(), Now.AddDays(7), revokedAt) : null;

        var (error, statusCode) = await _authService.RevokeTokenAsync(new RevokeTokenRequest { RefreshToken = "the-token" });

        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(storedToken?.RevokedAt, Is.EqualTo(exists ? revokedAt : null));
        _refreshTokenRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // ========== ChangePasswordAsync ==========

    private void SetupPasswordChange(User user)
    {
        _userRepositoryMock.Setup(x => x.GetByIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        // The current password is checked by the confirmation service (login counters, audit B3)
        _passwordConfirmationMock.Setup(x => x.ConfirmAsync(user, "OldPassword123", TestClientNetwork, It.IsAny<CancellationToken>()))
            .ReturnsAsync(PasswordConfirmationResult.Confirmed);
        _passwordConfirmationMock.Setup(x => x.ConfirmAsync(user, "WrongPassword", TestClientNetwork, It.IsAny<CancellationToken>()))
            .ReturnsAsync(PasswordConfirmationResult.Wrong);
        _passwordConfirmationMock.Setup(x => x.ConfirmAsync(user, "LockedPassword", TestClientNetwork, It.IsAny<CancellationToken>()))
            .ReturnsAsync(PasswordConfirmationResult.Locked);
        _passwordHasherMock.Setup(x => x.ValidatePasswordRequirements("NewPassword456"))
            .Returns(true);
        _passwordHasherMock.Setup(x => x.HashPassword("NewPassword456"))
            .Returns("hashedNewPassword");
    }

    // Regrese (security#6): změna hesla neodvolala refresh tokeny, ukradená session ji přežila.
    // Review security#6: odvolání i aktuální session uživatele po změně hesla do 60 minut potichu odhlásilo.
    // Server nepozná, který refresh token patří volajícímu, proto odvolá všechny a volajícímu vydá nový pár,
    // uložený ve stejném SaveChanges jako nové heslo a odvolání ostatních sessions.
    [Test]
    public async Task ChangePasswordAsync_ValidCurrentPassword_SetsPasswordRevokesSessionsAndIssuesAFreshOne()
    {
        var user = CreateTestUser();
        SetupPasswordChange(user);
        var stampBefore = user.SecurityStamp;
        var sessions = new List<RefreshToken> { CreateRefreshToken(user.Id), CreateRefreshToken(user.Id) };
        _refreshTokenRepositoryMock.Setup(x => x.GetActiveTokensByUserIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(sessions);
        var stampInTheFreshToken = Guid.Empty;
        _jwtServiceMock.Setup(x => x.GenerateToken(user, It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<DateTime?>()))
            .Callback((User u, Guid? _, string? _, DateTime? _, TeamRole? _) => stampInTheFreshToken = u.SecurityStamp)
            .Returns("fresh-jwt");
        RefreshToken? issued = null;
        _refreshTokenRepositoryMock.Setup(x => x.AddAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()))
            .Callback((RefreshToken t, CancellationToken _) => issued = t)
            .ReturnsAsync((RefreshToken t, CancellationToken _) => t);
        var allSavedTogether = false;
        _userRepositoryMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => allSavedTogether = user.PasswordHash == "hashedNewPassword"
                && sessions.All(t => t.RevokedAt == Now) && issued is not null)
            .Returns(Task.CompletedTask);
        _apiKeysMock.Setup(x => x.CountWorkingAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(2);

        var (response, error, statusCode) = await _authService.ChangePasswordAsync(user.Id,
            new ChangePasswordRequest { CurrentPassword = "OldPassword123", NewPassword = "NewPassword456" }, TestClientNetwork);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.Multiple(() =>
        {
            Assert.That(user.PasswordHash, Is.EqualTo("hashedNewPassword"));
            Assert.That(user.UpdatedAt, Is.EqualTo(Now));
            Assert.That(response!.Token, Is.EqualTo("fresh-jwt"));
            Assert.That(response.UserId, Is.EqualTo(user.Id));
            Assert.That(response.WorkingApiKeys, Is.EqualTo(2), "the keys of the REST API stay, the answer says so");
            Assert.That(sessions, Does.Not.Contain(issued));
            Assert.That(issued!.UserId, Is.EqualTo(user.Id));
            Assert.That(issued.UserSecurityStamp, Is.EqualTo(user.SecurityStamp));
            Assert.That(issued.RevokedAt, Is.Null);
            Assert.That(issued.TokenHash, Is.EqualTo(Sha256(response.RefreshToken)));
            Assert.That(sessions.Select(t => t.FamilyId), Does.Not.Contain(issued.FamilyId), "the fresh session is a new one, the replay of an old token does not touch it");
            Assert.That(user.SecurityStamp, Is.Not.EqualTo(stampBefore), "the new stamp invalidates the access tokens issued so far");
            Assert.That(stampInTheFreshToken, Is.EqualTo(user.SecurityStamp), "the fresh access token is issued with the new stamp");
            Assert.That(allSavedTogether, Is.True, "heslo, odvolání sessions a nový refresh token se ukládají jedním SaveChanges");
        });
        _userRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // The current password was entered for the change, so the fresh access token is a fresh sign-in too.
    [Test]
    public async Task ChangePasswordAsync_PutsTheMomentOfTheSignInIntoTheFreshAccessToken()
    {
        var user = CreateTestUser();
        SetupPasswordChange(user);

        await _authService.ChangePasswordAsync(user.Id,
            new ChangePasswordRequest { CurrentPassword = "OldPassword123", NewPassword = "NewPassword456" }, TestClientNetwork);

        _jwtServiceMock.Verify(x => x.GenerateToken(user, It.IsAny<Guid?>(), It.IsAny<string?>(), Now), Times.Once);
    }

    // An account Google made has no password to give: the change says where to set one, and no attempt is counted.
    [Test]
    public async Task ChangePasswordAsync_AccountWithoutAPassword_Is400_AndConfirmsNothing()
    {
        var user = CreateTestUser();
        user.HasPassword = false;
        SetupPasswordChange(user);

        var (response, error, statusCode) = await _authService.ChangePasswordAsync(
            user.Id, new ChangePasswordRequest { CurrentPassword = "OldPassword123", NewPassword = "NewPassword456" }, TestClientNetwork);

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(AuthService.NoPasswordYetMessage));
        _passwordConfirmationMock.Verify(
            x => x.ConfirmAsync(It.IsAny<User>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _userRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // A wrong current password is rejected before the new one is even validated; nothing is revoked or issued.
    // Too many wrong attempts (the login counters of the password checks, audit B3): 429, the password is not even verified.
    [TestCase("WrongPassword", "NewPassword456", true, 400, "Aktuální heslo je nesprávné.")]
    [TestCase("LockedPassword", "NewPassword456", true, 429, PasswordConfirmationService.LockedMessage)]
    [TestCase("OldPassword123", "short", true, 400, WeakPassword)]
    [TestCase("OldPassword123", "NewPassword456", false, 404, "Uživatel nenalezen.")]
    public async Task ChangePasswordAsync_Rejected_ReturnsExactErrorAndChangesNothing(
        string currentPassword, string newPassword, bool userExists, int expectedStatus, string expectedError)
    {
        var user = CreateTestUser();
        SetupPasswordChange(user);
        var stampBefore = user.SecurityStamp;
        _passwordHasherMock.Setup(x => x.ValidatePasswordRequirements("short")).Returns(false);
        if (!userExists)
            _userRepositoryMock.Setup(x => x.GetByIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync((User?)null);

        var (response, error, statusCode) = await _authService.ChangePasswordAsync(user.Id,
            new ChangePasswordRequest { CurrentPassword = currentPassword, NewPassword = newPassword }, TestClientNetwork);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        Assert.That(user.PasswordHash, Is.EqualTo("old-hashed-password"));
        Assert.That(user.SecurityStamp, Is.EqualTo(stampBefore), "a rejected change keeps the access tokens valid");
        _passwordHasherMock.Verify(x => x.HashPassword(It.IsAny<string>()), Times.Never);
        _userRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _refreshTokenRepositoryMock.Verify(x => x.GetActiveTokensByUserIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _refreshTokenRepositoryMock.Verify(x => x.AddAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()), Times.Never);
        _jwtServiceMock.Verify(x => x.GenerateToken(It.IsAny<User>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<DateTime?>()), Times.Never);
        if (currentPassword is "WrongPassword" or "LockedPassword")
            _passwordHasherMock.Verify(x => x.ValidatePasswordRequirements(It.IsAny<string>()), Times.Never);
        if (!userExists)
            _passwordConfirmationMock.Verify(
                x => x.ConfirmAsync(It.IsAny<User>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
