using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Authorization;
using Tabormat.Frontend.Auth;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Auth;

[TestFixture]
public class RefreshTokenServiceTests
{
    private static readonly TimeSpan SignalTimeout = TimeSpan.FromSeconds(10);

    private FakeBrowserStorage _localStorage = null!;
    private FakeConsentRequestStash _consentStash = null!;
    private TabormatAuthStateProvider _authStateProvider = null!;
    private StubHttpMessageHandler _api = null!;
    private HttpClient _httpClient = null!;
    private RefreshTokenService _sut = null!;
    private List<AuthenticationState> _notifiedStates = null!;

    [SetUp]
    public void SetUp()
    {
        _localStorage = new FakeBrowserStorage();
        _consentStash = new FakeConsentRequestStash("an-open-consent-request-of-this-tab");
        _authStateProvider = new TabormatAuthStateProvider(_localStorage, _consentStash);
        _notifiedStates = new List<AuthenticationState>();
        _authStateProvider.AuthenticationStateChanged += async task => _notifiedStates.Add(await task);
        _api = new StubHttpMessageHandler();
        _httpClient = new HttpClient(_api) { BaseAddress = new Uri("https://api.test.com") };
        _sut = new RefreshTokenService(_httpClient, _authStateProvider);
    }

    [TearDown]
    public void TearDown()
    {
        _httpClient.Dispose();
        _api.Dispose();
    }

    // ===== Successful refresh =====

    [Test]
    public async Task TryRefreshTokenAsync_Success_StoresRotatedTokens_SignsTheUserIn_AndReturnsTheResponse()
    {
        SeedSession("old-access", "old-refresh");
        var userId = Guid.NewGuid();
        var organizerId = Guid.NewGuid();
        var jwt = TestJwt.Create("jiří@tábor.cz", userId, "Organizer", organizerId, "Tábor Čtyřlístek");
        _api.RespondJson(new LoginResponse
        {
            Token = jwt,
            RefreshToken = "new-refresh",
            UserId = userId,
            Email = "jiří@tábor.cz",
            Role = UserRole.Organizer,
            OrganizerId = organizerId,
            FullName = "Tábor Čtyřlístek"
        });

        var result = await _sut.TryRefreshTokenAsync();

        var storedToken = await _authStateProvider.GetTokenAsync();
        var storedRefreshToken = await _authStateProvider.GetRefreshTokenAsync();
        var stateAfterReload = await _authStateProvider.GetAuthenticationStateAsync();
        Assert.Multiple(() =>
        {
            Assert.That(result, Is.Not.Null);
            Assert.That(result!.Token, Is.EqualTo(jwt));
            Assert.That(result.RefreshToken, Is.EqualTo("new-refresh"));
            Assert.That(result.UserId, Is.EqualTo(userId));
            Assert.That(result.Email, Is.EqualTo("jiří@tábor.cz"));
            Assert.That(result.Role, Is.EqualTo(UserRole.Organizer));
            Assert.That(result.OrganizerId, Is.EqualTo(organizerId));
            Assert.That(result.FullName, Is.EqualTo("Tábor Čtyřlístek"));
            Assert.That(storedToken, Is.EqualTo(jwt));
            Assert.That(storedRefreshToken, Is.EqualTo("new-refresh"));
            Assert.That(_notifiedStates, Has.Count.EqualTo(1));
            Assert.That(_notifiedStates[0].User.Identity?.IsAuthenticated, Is.True);
            Assert.That(_notifiedStates[0].User.IsInRole("Organizer"), Is.True);
            Assert.That(stateAfterReload.User.FindFirst(ClaimTypes.Email)?.Value, Is.EqualTo("jiří@tábor.cz"));
        });
    }

    [Test]
    public async Task TryRefreshTokenAsync_PostsTheStoredRefreshTokenAsJson_ToTheRefreshEndpoint()
    {
        SeedSession("access", "valid-refresh-token");
        RespondWithLogin("new-token", "new-refresh");

        await _sut.TryRefreshTokenAsync();

        var request = _api.Requests.Single();
        var body = JsonSerializer.Deserialize<RefreshTokenRequest>(request.Body!, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Multiple(() =>
        {
            Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(request.Uri, Is.EqualTo(new Uri("https://api.test.com/api/auth/refresh")));
            Assert.That(request.ContentType, Is.EqualTo("application/json"));
            Assert.That(body!.RefreshToken, Is.EqualTo("valid-refresh-token"));
        });
    }

    // Refresh tokens rotate: the next refresh must send the one the previous refresh returned.
    [Test]
    public async Task TryRefreshTokenAsync_SequentialCalls_SecondSendsTheRotatedRefreshToken()
    {
        SeedSession("access", "initial-refresh");
        RespondWithLogin("token1", "rotated-refresh");
        await _sut.TryRefreshTokenAsync();
        RespondWithLogin("token2", "refresh2");

        var second = await _sut.TryRefreshTokenAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_api.Requests.Select(r => SentRefreshToken(r)), Is.EqualTo(new[] { "initial-refresh", "rotated-refresh" }));
            Assert.That(second!.Token, Is.EqualTo("token2"));
        });
    }

    // ===== Nothing to refresh with =====

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public async Task TryRefreshTokenAsync_NoUsableRefreshToken_ReturnsNullWithoutCallingTheApi(string? storedRefreshToken)
    {
        _localStorage.Seed("refreshToken", storedRefreshToken);

        var result = await _sut.TryRefreshTokenAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.Null);
            Assert.That(_api.Requests, Is.Empty);
        });
    }

    // ===== Server rejected the refresh token: the session is over =====

    [TestCase(HttpStatusCode.Unauthorized)]
    [TestCase(HttpStatusCode.BadRequest)]
    public async Task TryRefreshTokenAsync_RejectedRefreshToken_LogsOutAndReturnsNull(HttpStatusCode status)
    {
        SeedSession("access-token", "refresh-token");
        _api.Respond(status);

        var result = await _sut.TryRefreshTokenAsync();

        await AssertLoggedOut(result);
    }

    [Test]
    public async Task TryRefreshTokenAsync_SuccessWithNullBody_LogsOutAndReturnsNull()
    {
        SeedSession("access-token", "refresh-token");
        _api.Respond(HttpStatusCode.OK, "null");

        var result = await _sut.TryRefreshTokenAsync();

        await AssertLoggedOut(result);
    }

    // ===== Transient failures: keep the session, the caller gets its 401 =====

    [TestCase(HttpStatusCode.Forbidden)]
    [TestCase(HttpStatusCode.NotFound)]
    [TestCase(HttpStatusCode.TooManyRequests)]
    [TestCase(HttpStatusCode.InternalServerError)]
    [TestCase(HttpStatusCode.BadGateway)]
    [TestCase(HttpStatusCode.ServiceUnavailable)]
    public async Task TryRefreshTokenAsync_TransientErrorStatus_KeepsSessionAndReturnsNull(HttpStatusCode status)
    {
        SeedSession("access-token", "refresh-token");
        _api.Respond(status);

        var result = await _sut.TryRefreshTokenAsync();

        await AssertSessionKept(result);
    }

    private static IEnumerable<TestCaseData> NetworkFailures()
    {
        yield return new TestCaseData(new HttpRequestException("Network error")).SetArgDisplayNames("HttpRequestException");
        yield return new TestCaseData(new TaskCanceledException("Timeout")).SetArgDisplayNames("TaskCanceledException");
    }

    [TestCaseSource(nameof(NetworkFailures))]
    public async Task TryRefreshTokenAsync_NetworkFailure_KeepsSessionAndReturnsNull(Exception failure)
    {
        SeedSession("access-token", "refresh-token");
        _api.Throw(failure);

        var result = await _sut.TryRefreshTokenAsync();

        await AssertSessionKept(result);
    }

    // A 200 whose body is not a login response (e.g. an HTML page from a proxy) fails only when it is deserialized.
    [Test]
    public async Task TryRefreshTokenAsync_SuccessWithUnreadableJsonBody_KeepsSessionAndReturnsNull()
    {
        SeedSession("access-token", "refresh-token");
        _api.Respond(HttpStatusCode.OK, "<html>proxy</html>");

        var result = await _sut.TryRefreshTokenAsync();

        await AssertSessionKept(result);
    }

    // A failure is not cached: the next 401 tries the refresh again.
    [Test]
    public async Task TryRefreshTokenAsync_AfterTransientFailure_NextCallTriesAgain()
    {
        SeedSession("access-token", "refresh-token");
        _api.Respond(HttpStatusCode.ServiceUnavailable);
        var first = await _sut.TryRefreshTokenAsync();
        RespondWithLogin("new-token", "new-refresh");

        var second = await _sut.TryRefreshTokenAsync();

        Assert.Multiple(() =>
        {
            Assert.That(first, Is.Null);
            Assert.That(second!.Token, Is.EqualTo("new-token"));
            Assert.That(_api.Requests, Has.Count.EqualTo(2));
        });
    }

    // ===== Single flight: concurrent 401s must not rotate the refresh token twice =====

    [Test]
    public async Task TryRefreshTokenAsync_ConcurrentCalls_ShareOneRequestAndItsResult()
    {
        SeedSession("access-token", "refresh-token");
        var requestArrived = new SemaphoreSlim(0);
        var answer = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        _api.Responder = _ =>
        {
            requestArrived.Release();
            return answer.Task;
        };

        var first = _sut.TryRefreshTokenAsync();
        Assert.That(await requestArrived.WaitAsync(SignalTimeout), Is.True, "the refresh request was not sent");
        var second = _sut.TryRefreshTokenAsync();
        answer.SetResult(StubHttpMessageHandler.Response(HttpStatusCode.OK,
            StubHttpMessageHandler.Json(new LoginResponse { Token = "new-token", RefreshToken = "new-refresh", Role = UserRole.Parent })));
        var results = await Task.WhenAll(first, second);

        Assert.Multiple(() =>
        {
            Assert.That(_api.Requests, Has.Count.EqualTo(1));
            Assert.That(results[0], Is.Not.Null);
            Assert.That(results[1], Is.SameAs(results[0]));
        });
    }

    // ===== Helpers =====

    private void SeedSession(string accessToken, string refreshToken)
    {
        _localStorage.Seed("authToken", accessToken);
        _localStorage.Seed("refreshToken", refreshToken);
    }

    private void RespondWithLogin(string token, string refreshToken) =>
        _api.RespondJson(new LoginResponse { Token = token, RefreshToken = refreshToken, UserId = Guid.NewGuid(), Email = "e@t.cz", Role = UserRole.Parent });

    private static string? SentRefreshToken(StubHttpMessageHandler.CapturedRequest request) =>
        JsonSerializer.Deserialize<RefreshTokenRequest>(request.Body!, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.RefreshToken;

    private async Task AssertLoggedOut(LoginResponse? result)
    {
        var token = await _authStateProvider.GetTokenAsync();
        var refreshToken = await _authStateProvider.GetRefreshTokenAsync();
        Assert.Multiple(() =>
        {
            Assert.That(result, Is.Null);
            Assert.That(token, Is.Null);
            Assert.That(refreshToken, Is.Null);
            Assert.That(_notifiedStates, Has.Count.EqualTo(1));
            Assert.That(_notifiedStates[0].User.Identity?.IsAuthenticated, Is.False);
            Assert.That(_consentStash.RequestId, Is.Null, "a session that is over takes the open consent request of the tab along (D-119)");
        });
    }

    private async Task AssertSessionKept(LoginResponse? result)
    {
        var token = await _authStateProvider.GetTokenAsync();
        var refreshToken = await _authStateProvider.GetRefreshTokenAsync();
        Assert.Multiple(() =>
        {
            Assert.That(result, Is.Null);
            Assert.That(token, Is.EqualTo("access-token"));
            Assert.That(refreshToken, Is.EqualTo("refresh-token"));
            Assert.That(_notifiedStates, Is.Empty);
            Assert.That(_consentStash.RequestId, Is.Not.Null, "a session that goes on keeps the open consent request");
        });
    }
}
