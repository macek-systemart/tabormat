using System.Net;
using System.Text;
using Tabormat.Frontend.Auth;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Auth;

[TestFixture]
public class AuthorizationMessageHandlerTests
{
    private static readonly TimeSpan SignalTimeout = TimeSpan.FromSeconds(10);

    private FakeBrowserStorage _localStorage = null!;
    private TabormatAuthStateProvider _authStateProvider = null!;
    private FakeRefreshTokenService _refreshTokenService = null!;
    private StubHttpMessageHandler _api = null!;
    private HttpClient _httpClient = null!;

    [SetUp]
    public void SetUp()
    {
        _localStorage = new FakeBrowserStorage();
        _authStateProvider = new TabormatAuthStateProvider(_localStorage, new FakeConsentRequestStash());
        _refreshTokenService = new FakeRefreshTokenService();
        _api = new StubHttpMessageHandler();
        _httpClient = new HttpClient(new AuthorizationMessageHandler(_authStateProvider, _refreshTokenService) { InnerHandler = _api })
        {
            BaseAddress = new Uri("https://api.test.com")
        };
    }

    [TearDown]
    public void TearDown()
    {
        _httpClient.Dispose();
        _api.Dispose();
    }

    // ===== Bearer token =====

    [TestCase("GET")]
    [TestCase("POST")]
    [TestCase("PUT")]
    [TestCase("DELETE")]
    [TestCase("PATCH")]
    public async Task SendAsync_WithToken_AddsBearerHeader(string method)
    {
        _localStorage.Seed("authToken", "my-token");

        await _httpClient.SendAsync(new HttpRequestMessage(new HttpMethod(method), "/api/test"));

        Assert.That(_api.Requests.Single().Authorization, Is.EqualTo("Bearer my-token"));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public async Task SendAsync_NoUsableToken_SendsNoAuthorizationHeader(string? storedToken)
    {
        _localStorage.Seed("authToken", storedToken);

        await _httpClient.GetAsync("/api/test");

        Assert.That(_api.Requests.Single().Authorization, Is.Null);
    }

    [Test]
    public async Task SendAsync_ExistingAuthHeader_OverwrittenWithStoredToken()
    {
        _localStorage.Seed("authToken", "real-token");
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/test");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "old-token");

        await _httpClient.SendAsync(request);

        Assert.That(_api.Requests.Single().Authorization, Is.EqualTo("Bearer real-token"));
    }

    // ===== Responses other than an expired session =====

    [TestCase(HttpStatusCode.OK)]
    [TestCase(HttpStatusCode.Created)]
    [TestCase(HttpStatusCode.NoContent)]
    [TestCase(HttpStatusCode.BadRequest)]
    [TestCase(HttpStatusCode.Forbidden)]
    [TestCase(HttpStatusCode.NotFound)]
    [TestCase(HttpStatusCode.Conflict)]
    [TestCase(HttpStatusCode.InternalServerError)]
    [TestCase(HttpStatusCode.ServiceUnavailable)]
    public async Task SendAsync_NonUnauthorizedStatus_ReturnedAsIs_WithoutRefresh(HttpStatusCode statusCode)
    {
        _localStorage.Seed("authToken", "valid-token");
        _api.Respond(statusCode);

        var response = await _httpClient.GetAsync("/api/test");

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(statusCode));
            Assert.That(_refreshTokenService.RefreshCallCount, Is.EqualTo(0));
            Assert.That(_api.Requests, Has.Count.EqualTo(1));
        });
    }

    // A 401 without a token (wrong password at login) is not an expired session.
    [Test]
    public async Task SendAsync_NoToken_401_ReturnedWithoutRefresh()
    {
        _api.Respond(HttpStatusCode.Unauthorized);

        var response = await _httpClient.GetAsync("/api/auth/login");

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(_refreshTokenService.RefreshCallCount, Is.EqualTo(0));
            Assert.That(_api.Requests, Has.Count.EqualTo(1));
        });
    }

    // ===== 401 with a token: refresh and retry =====

    [Test]
    public async Task SendAsync_401_RefreshSucceeds_RetriesACloneOfTheRequestWithTheNewToken_AndStoresTokens()
    {
        _localStorage.Seed("authToken", "expired-token");
        RespondUnauthorizedOnlyTo("expired-token");
        _refreshTokenService.RefreshResult = RefreshResult();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/camps/42/applications?draft=true")
        {
            Content = new StringContent("{\"name\":\"Čtyřlístek\"}", Encoding.UTF8, "application/json")
        };
        request.Headers.Add("X-Custom", "custom-value");

        var response = await _httpClient.SendAsync(request);

        var (original, retry) = (_api.Requests[0], _api.Requests[1]);
        var storedToken = await _authStateProvider.GetTokenAsync();
        var storedRefreshToken = await _authStateProvider.GetRefreshTokenAsync();
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(_api.Requests, Has.Count.EqualTo(2));
            Assert.That(_refreshTokenService.RefreshCallCount, Is.EqualTo(1));
            Assert.That(retry.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(retry.Uri, Is.EqualTo(original.Uri));
            Assert.That(retry.Uri!.PathAndQuery, Is.EqualTo("/api/camps/42/applications?draft=true"));
            Assert.That(retry.Body, Is.EqualTo("{\"name\":\"Čtyřlístek\"}"));
            Assert.That(retry.ContentType, Is.EqualTo("application/json"));
            Assert.That(retry.Headers["X-Custom"], Is.EqualTo("custom-value"));
            Assert.That(retry.Authorization, Is.EqualTo("Bearer refreshed-token"));
            Assert.That(storedToken, Is.EqualTo("refreshed-token"));
            Assert.That(storedRefreshToken, Is.EqualTo("refreshed-refresh-token"));
        });
    }

    [Test]
    public async Task SendAsync_401_GetRetry_HasNoBody()
    {
        _localStorage.Seed("authToken", "expired-token");
        RespondUnauthorizedOnlyTo("expired-token");
        _refreshTokenService.RefreshResult = RefreshResult();

        await _httpClient.GetAsync("/api/test");

        Assert.That(_api.Requests.Select(r => r.Body), Is.EqualTo(new string?[] { null, null }));
    }

    [Test]
    public async Task SendAsync_AfterSuccessfulRefresh_LaterRequestsUseTheNewToken()
    {
        _localStorage.Seed("authToken", "expired-token");
        RespondUnauthorizedOnlyTo("expired-token");
        _refreshTokenService.RefreshResult = RefreshResult();

        await _httpClient.GetAsync("/api/test1");
        await _httpClient.GetAsync("/api/test2");

        Assert.Multiple(() =>
        {
            Assert.That(_api.Requests.Select(r => r.Authorization),
                Is.EqualTo(new[] { "Bearer expired-token", "Bearer refreshed-token", "Bearer refreshed-token" }));
            Assert.That(_refreshTokenService.RefreshCallCount, Is.EqualTo(1));
        });
    }

    // Handler retries once; a retry that is still 401 is returned to the caller, no refresh loop.
    [Test]
    public async Task SendAsync_401_RetryStill401_ReturnsUnauthorized_AfterOneRefresh()
    {
        _localStorage.Seed("authToken", "expired-token");
        _api.Respond(HttpStatusCode.Unauthorized);
        _refreshTokenService.RefreshResult = RefreshResult();

        var response = await _httpClient.GetAsync("/api/test");

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(_api.Requests, Has.Count.EqualTo(2));
            Assert.That(_refreshTokenService.RefreshCallCount, Is.EqualTo(1));
        });
    }

    // Refresh unavailable or rejected: the caller gets the original 401; logging out is RefreshTokenService's job.
    [Test]
    public async Task SendAsync_401_RefreshFails_ReturnsOriginal401_WithoutRetry_KeepsTokensAndAuthState()
    {
        _localStorage.Seed("authToken", "expired-token");
        _localStorage.Seed("refreshToken", "refresh-token");
        _api.Respond(HttpStatusCode.Unauthorized);
        _refreshTokenService.RefreshResult = null;
        var authStateChanges = 0;
        _authStateProvider.AuthenticationStateChanged += _ => authStateChanges++;

        var response = await _httpClient.GetAsync("/api/test");

        var storedToken = await _authStateProvider.GetTokenAsync();
        var storedRefreshToken = await _authStateProvider.GetRefreshTokenAsync();
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(_api.Requests, Has.Count.EqualTo(1));
            Assert.That(_refreshTokenService.RefreshCallCount, Is.EqualTo(1));
            Assert.That(storedToken, Is.EqualTo("expired-token"));
            Assert.That(storedRefreshToken, Is.EqualTo("refresh-token"));
            Assert.That(authStateChanges, Is.EqualTo(0));
        });
    }

    // ===== Parallel requests after the access token expired =====

    [Test]
    public async Task SendAsync_401_TokenAlreadyRefreshedByParallelRequest_RetriesWithoutAnotherRefresh()
    {
        _localStorage.Seed("authToken", "expired-token");
        _api.Responder = async req =>
        {
            if (req.Headers.Authorization?.Parameter == "expired-token")
            {
                // While this request was in flight, another one refreshed the session.
                await _localStorage.SetAsync("authToken", "refreshed-token");
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            }

            return new HttpResponseMessage(HttpStatusCode.OK);
        };

        var response = await _httpClient.GetAsync("/api/test");

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(_refreshTokenService.RefreshCallCount, Is.EqualTo(0));
            Assert.That(_api.Requests[1].Authorization, Is.EqualTo("Bearer refreshed-token"));
        });
    }

    [Test]
    public async Task SendAsync_ConcurrentRequestsWithExpiredToken_BothWaitForTheSharedRefreshAndRetryWithTheNewToken()
    {
        _localStorage.Seed("authToken", "expired-token");
        RespondUnauthorizedOnlyTo("expired-token");
        var refreshGate = new TaskCompletionSource<LoginResponse?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _refreshTokenService.SharedRefresh = refreshGate.Task; // like RefreshTokenService: one shared in-flight refresh

        var first = _httpClient.GetAsync("/api/organizers/1/dashboard");
        var second = _httpClient.GetAsync("/api/organizers/1/camps");
        Assert.That(await _refreshTokenService.Requested.WaitAsync(SignalTimeout), Is.True, "first request did not ask for a refresh");
        Assert.That(await _refreshTokenService.Requested.WaitAsync(SignalTimeout), Is.True, "second request did not ask for a refresh");
        refreshGate.SetResult(RefreshResult());
        var responses = await Task.WhenAll(first, second);

        var retries = _api.Requests.Where(r => r.Authorization == "Bearer refreshed-token").Select(r => r.Uri!.AbsolutePath);
        Assert.Multiple(() =>
        {
            Assert.That(responses.Select(r => r.StatusCode), Is.All.EqualTo(HttpStatusCode.OK));
            Assert.That(retries, Is.EquivalentTo(new[] { "/api/organizers/1/dashboard", "/api/organizers/1/camps" }));
        });
    }

    // ===== Helpers =====

    private void RespondUnauthorizedOnlyTo(string expiredToken) =>
        _api.Responder = req => Task.FromResult(new HttpResponseMessage(
            req.Headers.Authorization?.Parameter == expiredToken ? HttpStatusCode.Unauthorized : HttpStatusCode.OK));

    private static LoginResponse RefreshResult() => new()
    {
        Token = "refreshed-token",
        RefreshToken = "refreshed-refresh-token",
        UserId = Guid.NewGuid(),
        Email = "user@test.cz",
        Role = UserRole.Organizer
    };

    private sealed class FakeRefreshTokenService : IRefreshTokenService
    {
        public LoginResponse? RefreshResult { get; set; }

        /// <summary>One in-flight refresh shared by every caller, like the real service.</summary>
        public Task<LoginResponse?>? SharedRefresh { get; set; }

        private int _refreshCallCount;

        public int RefreshCallCount => _refreshCallCount;

        /// <summary>Released once per refresh request, so a test can wait until the callers got that far.</summary>
        public SemaphoreSlim Requested { get; } = new(0);

        public Task<LoginResponse?> TryRefreshTokenAsync()
        {
            Interlocked.Increment(ref _refreshCallCount);
            Requested.Release();
            return SharedRefresh ?? Task.FromResult(RefreshResult);
        }
    }
}
