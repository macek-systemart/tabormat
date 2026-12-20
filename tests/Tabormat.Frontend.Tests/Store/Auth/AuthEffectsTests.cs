using Microsoft.AspNetCore.Components.Authorization;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Auth;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Store.Auth;

[TestFixture]
public class AuthEffectsTests
{
    private const string WrongCredentials = "Neplatný e-mail nebo heslo";
    private const string ServerError = "Chyba serveru. Zkuste to prosím znovu.";
    private const string ConnectionError = "Nepodařilo se připojit k serveru.";
    private const string UnexpectedError = "Nastala neočekávaná chyba. Zkuste to prosím znovu.";
    private const string RateLimited = "Příliš mnoho pokusů. Zkuste to prosím za minutu.";

    private FakeApiClient _apiClient = null!;
    private FakeBrowserStorage _localStorage = null!;
    private TabormatAuthStateProvider _authStateProvider = null!;
    private RecordingDispatcher _dispatcher = null!;
    private List<AuthenticationState> _notifiedStates = null!;
    private AuthEffects _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _apiClient = new FakeApiClient();
        _localStorage = new FakeBrowserStorage();
        _authStateProvider = new TabormatAuthStateProvider(_localStorage, new FakeConsentRequestStash());
        _notifiedStates = new List<AuthenticationState>();
        _authStateProvider.AuthenticationStateChanged += async task => _notifiedStates.Add(await task);
        _dispatcher = new RecordingDispatcher();
        _sut = new AuthEffects(_apiClient, _authStateProvider);
    }

    // ===== Login =====

    [Test]
    public async Task Login_Success_SendsCredentials_SignsIn_AndDispatchesTheMappedUser()
    {
        var userId = Guid.NewGuid();
        var organizerId = Guid.NewGuid();
        _apiClient.LoginResult = new LoginResponse
        {
            Token = "access-token",
            RefreshToken = "refresh-token",
            UserId = userId,
            Email = "jiří@tábor.cz",
            Role = UserRole.Organizer,
            OrganizerId = organizerId,
            FullName = "Tábor Čtyřlístek"
        };

        await _sut.HandleLoginAction(new LoginAction("jiří@tábor.cz", "tajneheslo"), _dispatcher);

        var storedToken = await _localStorage.GetAsync("authToken");
        var storedRefreshToken = await _localStorage.GetAsync("refreshToken");
        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.LastLoginRequest?.Email, Is.EqualTo("jiří@tábor.cz"));
            Assert.That(_apiClient.LastLoginRequest?.Password, Is.EqualTo("tajneheslo"));
            Assert.That(_dispatcher.Actions, Is.EqualTo(new object[]
            {
                new LoginSuccessAction(userId, "jiří@tábor.cz", "Organizer", organizerId, "Tábor Čtyřlístek")
            }));
            Assert.That(storedToken, Is.EqualTo("access-token"));
            Assert.That(storedRefreshToken, Is.EqualTo("refresh-token"));
            Assert.That(_notifiedStates.Single().User.IsInRole("Organizer"), Is.True);
        });
    }

    // D-092: the menu names the organizer's events after the types the login answer carries.
    [Test]
    public async Task Login_Success_CarriesTheEventTypes()
    {
        _apiClient.LoginResult = new LoginResponse
        {
            Token = "access-token", RefreshToken = "refresh-token", UserId = Guid.NewGuid(), Email = "org@tabor.cz",
            Role = UserRole.Organizer, OrganizerId = Guid.NewGuid(), FullName = "Tábor", EventTypes = [EventType.Training]
        };

        await _sut.HandleLoginAction(new LoginAction("org@tabor.cz", "tajneheslo"), _dispatcher);

        Assert.That(_dispatcher.OfType<LoginSuccessAction>().Single().EventTypes, Is.EqualTo(new[] { EventType.Training }));
    }

    [TestCase(TeamRole.Leader)]
    [TestCase(TeamRole.Viewer)]
    public async Task Login_KeepsTheTeamRoleOnTheIdentityAndInTheStore(TeamRole role)
    {
        _apiClient.LoginResult = new LoginResponse
        {
            UserId = Guid.NewGuid(), Email = "team@example.com", Role = UserRole.Organizer, OrganizerId = Guid.NewGuid(),
            FullName = "Člen týmu", TeamRole = role
        };

        await _sut.HandleLoginAction(new LoginAction("team@example.com", "test"), _dispatcher);

        var state = AuthReducers.ReduceLoginSuccessAction(new(), _dispatcher.OfType<LoginSuccessAction>().Single());
        Assert.That(state.FullName, Is.EqualTo("Člen týmu"));
        Assert.That(state.TeamRole, Is.EqualTo(role));
        Assert.That(TabormatAuthStateProvider.TeamRoleOf(_notifiedStates.Single().User), Is.EqualTo(role));
        Assert.That(AuthReducers.ReduceLogoutAction(state, new()).TeamRole, Is.Null);
    }

    private static IEnumerable<TestCaseData> LoginFailures()
    {
        yield return new TestCaseData(Problem(400, "Vlastní chybová zpráva"), "Vlastní chybová zpráva").SetArgDisplayNames("ProblemDetails with detail");
        yield return new TestCaseData(Problem(401, null), WrongCredentials).SetArgDisplayNames("ProblemDetails 401 without detail");
        yield return new TestCaseData(ApiErrorResponses.ServiceError(423, "Účet je dočasně zablokován."), "Účet je dočasně zablokován.").SetArgDisplayNames("service error body");
        yield return new TestCaseData(PlainApiException(401), WrongCredentials).SetArgDisplayNames("ApiException 401");
        yield return new TestCaseData(PlainApiException(500), ServerError).SetArgDisplayNames("ApiException 500");
        yield return new TestCaseData(PlainApiException(429), RateLimited).SetArgDisplayNames("ApiException 429 of the limiter");
        yield return new TestCaseData(new HttpRequestException("Connection refused"), ConnectionError).SetArgDisplayNames("HttpRequestException");
        yield return new TestCaseData(new InvalidOperationException("boom"), UnexpectedError).SetArgDisplayNames("unexpected exception");
    }

    [TestCaseSource(nameof(LoginFailures))]
    public async Task Login_Failure_DispatchesOneCzechFailure_AndStoresNoToken(Exception failure, string expectedMessage)
    {
        _apiClient.LoginException = failure;

        await _sut.HandleLoginAction(new LoginAction("user@test.cz", "spatne"), _dispatcher);

        var storedToken = await _localStorage.GetAsync("authToken");
        Assert.Multiple(() =>
        {
            Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new LoginFailureAction(expectedMessage) }));
            Assert.That(storedToken, Is.Null);
            Assert.That(_notifiedStates, Is.Empty);
        });
    }

    // D-059: the right password of an account whose e-mail is not verified yet is a 403 with the server's message; the
    // failure says so, and the login form offers the code entry instead of "wrong password".
    [Test]
    public async Task Login_UnverifiedEmail_DispatchesTheServerMessageMarkedAsNotVerified_AndStoresNoToken()
    {
        const string notVerified = "Váš e-mail zatím není ověřený. Zadejte kód, který jsme vám poslali, nebo si pošlete nový.";
        _apiClient.LoginException = ApiErrorResponses.ServiceError(403, notVerified);

        await _sut.HandleLoginAction(new LoginAction("novy@rodic.cz", "Heslo-123"), _dispatcher);

        var storedToken = await _localStorage.GetAsync("authToken");
        Assert.Multiple(() =>
        {
            Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new LoginFailureAction(notVerified, EmailNotVerified: true) }));
            Assert.That(storedToken, Is.Null);
        });
    }

    // The answer of an accepted code carries the tokens: it signs in exactly like a login (D-059).
    [Test]
    public async Task EmailVerified_SignsInWithTheTokensOfTheAnswer_AndDispatchesTheMappedUser()
    {
        var userId = Guid.NewGuid();
        var response = new LoginResponse
        {
            Token = "verified-access-token", RefreshToken = "verified-refresh-token", UserId = userId,
            Email = "novy@rodic.cz", Role = UserRole.Parent
        };

        await _sut.HandleEmailVerifiedAction(new EmailVerifiedAction(response), _dispatcher);

        var storedToken = await _localStorage.GetAsync("authToken");
        var storedRefreshToken = await _localStorage.GetAsync("refreshToken");
        Assert.Multiple(() =>
        {
            Assert.That(storedToken, Is.EqualTo("verified-access-token"));
            Assert.That(storedRefreshToken, Is.EqualTo("verified-refresh-token"));
            Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new LoginSuccessAction(userId, "novy@rodic.cz", "Parent", null, null) }));
            Assert.That(_notifiedStates.Single().User.IsInRole("Parent"), Is.True);
        });
    }

    // ===== Register =====

    [Test]
    public async Task Register_Success_SendsEveryField_AndDispatchesSuccessWithoutSigningIn()
    {
        var action = new RegisterAction(
            "org@tábor.cz", "heslo12345", UserRole.Organizer,
            OrganizationName: "Tábor Čtyřlístek z.s.", ShortName: "Čtyřlístek", Website: "https://ctyrlistek.cz",
            ContactEmail: "info@ctyrlistek.cz", ContactPhone: "+420 777 123 456",
            BillingName: "Čtyřlístek z.s.", ICO: "12345678", DIC: "CZ12345678", Street: "Lesní 1", City: "Jihlava",
            PostalCode: "586 01", Country: "CZ", BankAccount: "123456789/0100", BankAccountIBAN: "CZ6501000000000123456789",
            IsVatPayer: true);

        await _sut.HandleRegisterAction(action, _dispatcher);

        var sent = _apiClient.LastRegisterRequest!;
        var storedToken = await _localStorage.GetAsync("authToken");
        Assert.Multiple(() =>
        {
            Assert.That(sent.Email, Is.EqualTo("org@tábor.cz"));
            Assert.That(sent.Password, Is.EqualTo("heslo12345"));
            Assert.That(sent.Role, Is.EqualTo(UserRole.Organizer));
            Assert.That(sent.OrganizationName, Is.EqualTo("Tábor Čtyřlístek z.s."));
            Assert.That(sent.ShortName, Is.EqualTo("Čtyřlístek"));
            Assert.That(sent.Website, Is.EqualTo("https://ctyrlistek.cz"));
            Assert.That(sent.ContactEmail, Is.EqualTo("info@ctyrlistek.cz"));
            Assert.That(sent.ContactPhone, Is.EqualTo("+420 777 123 456"));
            Assert.That(sent.BillingName, Is.EqualTo("Čtyřlístek z.s."));
            Assert.That(sent.ICO, Is.EqualTo("12345678"));
            Assert.That(sent.DIC, Is.EqualTo("CZ12345678"));
            Assert.That(sent.Street, Is.EqualTo("Lesní 1"));
            Assert.That(sent.City, Is.EqualTo("Jihlava"));
            Assert.That(sent.PostalCode, Is.EqualTo("586 01"));
            Assert.That(sent.Country, Is.EqualTo("CZ"));
            Assert.That(sent.BankAccount, Is.EqualTo("123456789/0100"));
            Assert.That(sent.BankAccountIBAN, Is.EqualTo("CZ6501000000000123456789"));
            Assert.That(sent.IsVatPayer, Is.True);
            Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new RegisterSuccessAction() }));
            Assert.That(storedToken, Is.Null);
        });
    }

    private static IEnumerable<TestCaseData> RegisterFailures()
    {
        // D-059: no 409 any more – a registered e-mail answers 202 like a new one.
        yield return new TestCaseData(Problem(400, "Vlastní chybová zpráva"), "Vlastní chybová zpráva").SetArgDisplayNames("ProblemDetails with detail");
        yield return new TestCaseData(Problem(400, null), "Registrace se nezdařila. Zkuste to prosím znovu.").SetArgDisplayNames("ProblemDetails without detail");
        yield return new TestCaseData(PlainApiException(429), RateLimited).SetArgDisplayNames("ApiException 429 of the limiter");
        yield return new TestCaseData(PlainApiException(500), ServerError).SetArgDisplayNames("ApiException 500");
        yield return new TestCaseData(new HttpRequestException("Connection refused"), ConnectionError).SetArgDisplayNames("HttpRequestException");
        yield return new TestCaseData(new InvalidOperationException("boom"), UnexpectedError).SetArgDisplayNames("unexpected exception");
    }

    [TestCaseSource(nameof(RegisterFailures))]
    public async Task Register_Failure_DispatchesOneCzechFailure(Exception failure, string expectedMessage)
    {
        _apiClient.RegisterException = failure;

        await _sut.HandleRegisterAction(new RegisterAction("user@test.cz", "heslo12345", UserRole.Parent), _dispatcher);

        Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new RegisterFailureAction(expectedMessage) }));
    }

    // ===== Logout =====

    [Test]
    public async Task Logout_RevokesTheStoredRefreshToken_ThenClearsTheSession()
    {
        SeedSession();

        await _sut.HandleLogoutAction(new LogoutAction(), _dispatcher);

        Assert.That(_apiClient.LastRevokeRequest?.RefreshToken, Is.EqualTo("refresh-token"));
        await AssertLoggedOut();
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public async Task Logout_NoRefreshToken_SkipsRevoke_AndLogsOut(string? refreshToken)
    {
        _localStorage.Seed("authToken", "access-token");
        _localStorage.Seed("refreshToken", refreshToken);

        await _sut.HandleLogoutAction(new LogoutAction(), _dispatcher);

        Assert.That(_apiClient.RevokeCallCount, Is.EqualTo(0));
        await AssertLoggedOut();
    }

    // The server already ended the session (deleted account): a revoke would only answer 401.
    [Test]
    public async Task Logout_WithoutServerRevoke_SkipsRevoke_AndLogsOut()
    {
        SeedSession();

        await _sut.HandleLogoutAction(new LogoutAction(RevokeRefreshToken: false), _dispatcher);

        Assert.That(_apiClient.RevokeCallCount, Is.EqualTo(0));
        await AssertLoggedOut();
    }

    private static IEnumerable<TestCaseData> RevokeFailures()
    {
        yield return new TestCaseData(PlainApiException(500)).SetArgDisplayNames("ApiException");
        yield return new TestCaseData(new HttpRequestException("Network error")).SetArgDisplayNames("HttpRequestException");
    }

    [TestCaseSource(nameof(RevokeFailures))]
    public async Task Logout_RevokeFails_StillLogsOut(Exception failure)
    {
        SeedSession();
        _apiClient.RevokeException = failure;

        await _sut.HandleLogoutAction(new LogoutAction(), _dispatcher);

        Assert.That(_apiClient.RevokeCallCount, Is.EqualTo(1));
        await AssertLoggedOut();
    }

    // The logout clears whatever tokens are stored once the revoke answers: an account signed in meanwhile (switching accounts on the demo) must not lose its session.
    [Test]
    public async Task Login_WhileTheLogoutIsStillRevoking_KeepsTheNewSession()
    {
        SeedSession();
        var revoke = new TaskCompletionSource();
        _apiClient.OnRevoke = () => revoke.Task;
        _apiClient.LoginResult = new LoginResponse { Token = "new-access", RefreshToken = "new-refresh", UserId = Guid.NewGuid(), Email = "rodic@tabor.cz", Role = UserRole.Parent };

        var logout = _sut.HandleLogoutAction(new LogoutAction(), _dispatcher);
        var login = _sut.HandleLoginAction(new LoginAction("rodic@tabor.cz", "tajneheslo"), _dispatcher);
        revoke.SetResult();
        await Task.WhenAll(logout, login);

        var token = await _localStorage.GetAsync("authToken");
        var refreshToken = await _localStorage.GetAsync("refreshToken");
        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.LastRevokeRequest?.RefreshToken, Is.EqualTo("refresh-token"), "the old session is revoked");
            Assert.That(token, Is.EqualTo("new-access"));
            Assert.That(refreshToken, Is.EqualTo("new-refresh"));
            Assert.That(_notifiedStates[^1].User.Identity?.IsAuthenticated, Is.True);
            Assert.That(_dispatcher.Actions.Single(), Is.InstanceOf<LoginSuccessAction>());
        });
    }

    // ===== Store initialized (page load with a stored session) =====

    [Test]
    public async Task StoreInitialized_SignedIn_SetsUserWithFreshOrganizerName_ThenMarksStoreInitialized()
    {
        var userId = Guid.NewGuid();
        var organizerId = Guid.NewGuid();
        _localStorage.Seed("authToken", TestJwt.Create("user@test.cz", userId, "Organizer", organizerId, "Stará organizace"));
        _apiClient.MeResult = new CurrentUserResponse
        {
            UserId = userId, Email = "user@test.cz", Role = UserRole.Organizer, OrganizerId = organizerId, OrganizerName = "Aktualizovaná organizace"
        };

        await _sut.HandleStoreInitializedAction(_dispatcher);

        Assert.That(_dispatcher.Actions, Is.EqualTo(new object[]
        {
            new SetUserAction(userId, "user@test.cz", "Organizer", organizerId, "Aktualizovaná organizace"),
            new AuthStoreInitializedAction()
        }));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Reload_ShowsTheMemberNotTheOrganization_EvenWhenMeIsUnavailable(bool offline)
    {
        var userId = Guid.NewGuid();
        var organizerId = Guid.NewGuid();
        _localStorage.Seed("authToken", TestJwt.Create("team@example.com", userId, "Organizer", organizerId, "Člen", "Leader"));
        if (offline)
            _apiClient.MeException = new HttpRequestException();
        else
            _apiClient.MeResult = new CurrentUserResponse
            {
                UserId = userId, OrganizerId = organizerId, Role = UserRole.Organizer, OrganizerName = "Organizace",
                TeamRole = TeamRole.Viewer, TeamMemberName = "Člen týmu"
            };

        await _sut.HandleStoreInitializedAction(_dispatcher);

        var state = AuthReducers.ReduceSetUserAction(new(), _dispatcher.OfType<SetUserAction>().Single());
        Assert.That(state.TeamRole, Is.EqualTo(offline ? TeamRole.Leader : TeamRole.Viewer));
        Assert.That(state.FullName, Is.EqualTo(offline ? "Člen" : "Člen týmu"));
        Assert.That(state.OrganizerId, Is.EqualTo(organizerId));
    }

    // After a reload the types come from GET api/auth/me (the JWT carries none).
    [Test]
    public async Task StoreInitialized_SignedIn_TakesTheEventTypesFromTheCurrentUser()
    {
        var userId = Guid.NewGuid();
        var organizerId = Guid.NewGuid();
        _localStorage.Seed("authToken", TestJwt.Create("user@test.cz", userId, "Organizer", organizerId, "Organizace"));
        _apiClient.MeResult = new CurrentUserResponse
        {
            UserId = userId, Email = "user@test.cz", Role = UserRole.Organizer, OrganizerId = organizerId, OrganizerName = "Organizace",
            EventTypes = [EventType.Camp, EventType.Other]
        };

        await _sut.HandleStoreInitializedAction(_dispatcher);

        Assert.That(_dispatcher.OfType<SetUserAction>().Single().EventTypes, Is.EqualTo(new[] { EventType.Camp, EventType.Other }));
    }

    // Without the answer the context is unknown (null), which the menu reads as "akce", never as "tábory".
    [Test]
    public async Task StoreInitialized_ApiFails_LeavesTheEventTypesUnknown()
    {
        _localStorage.Seed("authToken", TestJwt.Create("user@test.cz", Guid.NewGuid(), "Organizer", fullName: "JWT organizace"));
        _apiClient.MeException = new HttpRequestException("Connection refused");

        await _sut.HandleStoreInitializedAction(_dispatcher);

        Assert.That(_dispatcher.OfType<SetUserAction>().Single().EventTypes, Is.Null);
    }

    [Test]
    public async Task StoreInitialized_ApiFails_FallsBackToTheJwtName()
    {
        var userId = Guid.NewGuid();
        _localStorage.Seed("authToken", TestJwt.Create("user@test.cz", userId, "Organizer", fullName: "JWT organizace"));
        _apiClient.MeException = new HttpRequestException("Connection refused");

        await _sut.HandleStoreInitializedAction(_dispatcher);

        Assert.That(_dispatcher.OfType<SetUserAction>().Single().FullName, Is.EqualTo("JWT organizace"));
    }

    // After a reset of the demo the token of its old account is valid for up to an hour: the dashboard showed nothing but errors until the visitor signed out.
    [Test]
    public async Task StoreInitialized_TheAccountIsGone_EndsTheSession()
    {
        _localStorage.Seed("authToken", TestJwt.Create("user@test.cz", Guid.NewGuid(), "Organizer", Guid.NewGuid(), "Smazaná organizace"));
        _localStorage.Seed("refreshToken", "refresh-token");
        _apiClient.MeException = ApiErrorResponses.ServiceError(404, "Uživatel nenalezen.");

        await _sut.HandleStoreInitializedAction(_dispatcher);

        var storedToken = await _localStorage.GetAsync("authToken");
        var storedRefreshToken = await _localStorage.GetAsync("refreshToken");
        Assert.Multiple(() =>
        {
            Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new AuthStoreInitializedAction() }));
            Assert.That((storedToken, storedRefreshToken), Is.EqualTo(((string?)null, (string?)null)));
            Assert.That(_notifiedStates.Single().User.Identity?.IsAuthenticated, Is.Not.True);
        });
    }

    [Test]
    public async Task StoreInitialized_ApiReturnsNoOrganizerName_FallsBackToTheJwtName()
    {
        var userId = Guid.NewGuid();
        _localStorage.Seed("authToken", TestJwt.Create("user@test.cz", userId, "Organizer", fullName: "JWT organizace"));
        _apiClient.MeResult = new CurrentUserResponse { UserId = userId, Email = "user@test.cz", Role = UserRole.Organizer, OrganizerName = null };

        await _sut.HandleStoreInitializedAction(_dispatcher);

        Assert.That(_dispatcher.OfType<SetUserAction>().Single().FullName, Is.EqualTo("JWT organizace"));
    }

    [Test]
    public async Task StoreInitialized_SessionRejectedDuringStartup_DoesNotMarkUserSignedIn()
    {
        // A parent who signed in more than 7 days ago opens a shared /parent/camps/{id}/apply link: MeAsync gets
        // 401, the refresh token is rejected and RefreshTokenService logs out. The store must stay anonymous so the
        // public page shows its sign-in step instead of acting on a dead session.
        _localStorage.Seed("authToken", TestJwt.Create("rodic@test.cz", Guid.NewGuid(), "Parent"));
        _apiClient.OnMe = () => _authStateProvider.LogoutAsync();
        _apiClient.MeException = PlainApiException(401);

        await _sut.HandleStoreInitializedAction(_dispatcher);

        Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new AuthStoreInitializedAction() }));
    }

    [Test]
    public async Task StoreInitialized_NoToken_OnlyMarksStoreInitialized()
    {
        await _sut.HandleStoreInitializedAction(_dispatcher);

        Assert.Multiple(() =>
        {
            Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new AuthStoreInitializedAction() }));
            Assert.That(_apiClient.MeCallCount, Is.EqualTo(0));
        });
    }

    // ===== Helpers =====

    private void SeedSession()
    {
        _localStorage.Seed("authToken", "access-token");
        _localStorage.Seed("refreshToken", "refresh-token");
    }

    private async Task AssertLoggedOut()
    {
        var token = await _localStorage.GetAsync("authToken");
        var refreshToken = await _localStorage.GetAsync("refreshToken");
        Assert.Multiple(() =>
        {
            Assert.That(token, Is.Null);
            Assert.That(refreshToken, Is.Null);
            Assert.That(_notifiedStates.Single().User.Identity?.IsAuthenticated, Is.False);
            Assert.That(_dispatcher.Actions, Is.Empty);
        });
    }

    private static ApiException<ProblemDetails> Problem(int status, string? detail) =>
        new("error", status, "response", new Dictionary<string, IEnumerable<string>>(), new ProblemDetails { Detail = detail }, null!);

    private static ApiException PlainApiException(int status) =>
        new("error", status, "", new Dictionary<string, IEnumerable<string>>(), null!);

    private sealed class FakeApiClient : FakeTabormatApiClientBase
    {
        public LoginResponse? LoginResult { get; set; }
        public Exception? LoginException { get; set; }
        public LoginRequest? LastLoginRequest { get; private set; }

        public Exception? RegisterException { get; set; }
        public RegisterRequest? LastRegisterRequest { get; private set; }

        public RevokeTokenRequest? LastRevokeRequest { get; private set; }
        public Exception? RevokeException { get; set; }
        public Func<Task>? OnRevoke { get; set; }
        public int RevokeCallCount { get; private set; }

        public CurrentUserResponse? MeResult { get; set; }
        public Exception? MeException { get; set; }
        public Func<Task>? OnMe { get; set; }
        public int MeCallCount { get; private set; }

        public override Task<LoginResponse> LoginAsync(LoginRequest body, CancellationToken cancellationToken = default)
        {
            LastLoginRequest = body;
            return LoginException is null ? Task.FromResult(LoginResult!) : Task.FromException<LoginResponse>(LoginException);
        }

        public override Task<MessageResponse> RegisterAsync(RegisterRequest body, CancellationToken cancellationToken = default)
        {
            LastRegisterRequest = body;
            return RegisterException is null
                ? Task.FromResult(new MessageResponse { Message = "Na zadanou adresu jsme poslali e-mail s dalším postupem." })
                : Task.FromException<MessageResponse>(RegisterException);
        }

        public override async Task<CurrentUserResponse> GetCurrentUserAsync(CancellationToken cancellationToken = default)
        {
            MeCallCount++;
            if (OnMe != null) await OnMe();
            if (MeException != null) throw MeException;
            return MeResult ?? new CurrentUserResponse();
        }

        public override async Task<MessageResponse> RevokeTokenAsync(RevokeTokenRequest body, CancellationToken cancellationToken = default)
        {
            RevokeCallCount++;
            LastRevokeRequest = body;
            if (OnRevoke != null) await OnRevoke();
            if (RevokeException != null) throw RevokeException;
            return new MessageResponse { Message = "Token byl úspěšně zneplatněn." };
        }
    }
}
