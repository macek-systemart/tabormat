using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Tabormat.Frontend.Auth;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Auth;

[TestFixture]
public class TabormatAuthStateProviderTests
{
    private FakeBrowserStorage _localStorage = null!;
    private FakeConsentRequestStash _consentStash = null!;
    private TabormatAuthStateProvider _sut = null!;
    private List<AuthenticationState> _notifiedStates = null!;

    [SetUp]
    public void SetUp()
    {
        _localStorage = new FakeBrowserStorage();
        _consentStash = new FakeConsentRequestStash();
        _sut = new TabormatAuthStateProvider(_localStorage, _consentStash);
        _notifiedStates = new List<AuthenticationState>();
        _sut.AuthenticationStateChanged += async task => _notifiedStates.Add(await task);
    }

    // ===== GetAuthenticationStateAsync (page load: the state comes from the stored JWT) =====

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("not.a.valid.jwt.token")]
    [TestCase("abcdef123456")]
    public async Task GetAuthenticationStateAsync_NoReadableToken_ReturnsAnonymous(string? storedToken)
    {
        _localStorage.Seed("authToken", storedToken);

        var state = await _sut.GetAuthenticationStateAsync();

        Assert.Multiple(() =>
        {
            Assert.That(state.User.Identity?.IsAuthenticated, Is.False);
            Assert.That(state.User.Claims, Is.Empty);
        });
    }

    [Test]
    public async Task GetAuthenticationStateAsync_ValidToken_MapsAllClaims()
    {
        var userId = Guid.NewGuid();
        var organizerId = Guid.NewGuid();
        _localStorage.Seed("authToken", TestJwt.Create("jiří@tábor.cz", userId, "Organizer", organizerId, "Tábor Čtyřlístek"));

        var user = (await _sut.GetAuthenticationStateAsync()).User;

        Assert.Multiple(() =>
        {
            Assert.That(user.Identity?.IsAuthenticated, Is.True);
            Assert.That(user.Identity?.AuthenticationType, Is.EqualTo("jwt"));
            Assert.That(user.FindFirst(ClaimTypes.NameIdentifier)?.Value, Is.EqualTo(userId.ToString()));
            Assert.That(user.FindFirst(ClaimTypes.Email)?.Value, Is.EqualTo("jiří@tábor.cz"));
            Assert.That(user.IsInRole("Organizer"), Is.True);
            Assert.That(user.FindFirst("organizerId")?.Value, Is.EqualTo(organizerId.ToString()));
            Assert.That(user.FindFirst("fullName")?.Value, Is.EqualTo("Tábor Čtyřlístek"));
        });
    }

    [TestCase("Parent")]
    [TestCase("Admin")]
    public async Task GetAuthenticationStateAsync_TokenWithoutOrganizer_HasRoleAndNoOrganizerClaims(string role)
    {
        _localStorage.Seed("authToken", TestJwt.Create("user@test.cz", Guid.NewGuid(), role));

        var user = (await _sut.GetAuthenticationStateAsync()).User;

        Assert.Multiple(() =>
        {
            Assert.That(user.IsInRole(role), Is.True);
            Assert.That(user.FindFirst("organizerId"), Is.Null);
            Assert.That(user.FindFirst("fullName"), Is.Null);
        });
    }

    // ===== LoginAsync =====

    [TestCase("Organizer")]
    [TestCase("Parent")]
    [TestCase("Admin")]
    public async Task LoginAsync_StoresBothTokens_AndNotifiesTheSignedInUserOnce(string role)
    {
        var userId = Guid.NewGuid();
        Guid? organizerId = role == "Organizer" ? Guid.NewGuid() : null;

        await _sut.LoginAsync(new LoginResponse
        {
            Token = "access-token",
            RefreshToken = "refresh-token",
            UserId = userId,
            Email = "jiří@tábor.cz",
            Role = Enum.Parse<UserRole>(role),
            OrganizerId = organizerId,
            FullName = "Jiří Novák"
        });

        var storedToken = await _localStorage.GetAsync("authToken");
        var storedRefreshToken = await _localStorage.GetAsync("refreshToken");
        Assert.That(_notifiedStates, Has.Count.EqualTo(1));
        var user = _notifiedStates[0].User;
        Assert.Multiple(() =>
        {
            Assert.That(storedToken, Is.EqualTo("access-token"));
            Assert.That(storedRefreshToken, Is.EqualTo("refresh-token"));
            Assert.That(user.Identity?.IsAuthenticated, Is.True);
            Assert.That(user.Identity?.AuthenticationType, Is.EqualTo("jwt"));
            Assert.That(user.FindFirst(ClaimTypes.NameIdentifier)?.Value, Is.EqualTo(userId.ToString()));
            Assert.That(user.FindFirst(ClaimTypes.Email)?.Value, Is.EqualTo("jiří@tábor.cz"));
            Assert.That(user.IsInRole(role), Is.True);
            Assert.That(user.FindFirst("organizerId")?.Value, Is.EqualTo(organizerId?.ToString()));
            Assert.That(user.FindFirst("fullName")?.Value, Is.EqualTo("Jiří Novák"));
        });
    }

    [Test]
    public async Task LoginAsync_MultipleTimes_LastLoginWins()
    {
        await _sut.LoginAsync(new LoginResponse { Token = "first", RefreshToken = "first-refresh", Email = "a@test.cz", Role = UserRole.Parent });
        await _sut.LoginAsync(new LoginResponse { Token = "second", RefreshToken = "second-refresh", Email = "b@test.cz", Role = UserRole.Organizer });

        var token = await _sut.GetTokenAsync();
        var refreshToken = await _sut.GetRefreshTokenAsync();
        Assert.Multiple(() =>
        {
            Assert.That(token, Is.EqualTo("second"));
            Assert.That(refreshToken, Is.EqualTo("second-refresh"));
            Assert.That(_notifiedStates[^1].User.FindFirst(ClaimTypes.Email)?.Value, Is.EqualTo("b@test.cz"));
        });
    }

    // ===== LogoutAsync =====

    // D-119: the open consent request of this tab belongs to the user who opened it; whoever signs in next in this tab must not inherit it. Both the logout of the
    // user and the forced logout of a session that cannot be refreshed end here.
    [Test]
    public async Task LogoutAsync_DropsTheOpenConsentRequestOfThisTab()
    {
        var stash = new FakeConsentRequestStash("a-request-id-of-the-user-who-signs-out");
        var sut = new TabormatAuthStateProvider(_localStorage, stash);

        await sut.LogoutAsync();

        Assert.Multiple(() =>
        {
            Assert.That(stash.RequestId, Is.Null);
            Assert.That(stash.ClearCount, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task LogoutAsync_WhenTheConsentScriptIsNotThere_StillEndsTheSession()
    {
        _localStorage.Seed("authToken", TestJwt.Create("user@test.cz", Guid.NewGuid(), "Parent"));
        _localStorage.Seed("refreshToken", "refresh-token");
        var sut = new TabormatAuthStateProvider(_localStorage, new FakeConsentRequestStash { ClearThrows = true });

        await sut.LogoutAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_localStorage.GetAsync("authToken").Result, Is.Null);
            Assert.That(_localStorage.GetAsync("refreshToken").Result, Is.Null);
        });
    }

    [Test]
    public async Task LogoutAsync_ClearsBothTokens_NotifiesAnonymousOnce_AndTheNextLoadIsAnonymous()
    {
        _localStorage.Seed("authToken", TestJwt.Create("user@test.cz", Guid.NewGuid(), "Parent"));
        _localStorage.Seed("refreshToken", "refresh-token");

        await _sut.LogoutAsync();

        var storedToken = await _localStorage.GetAsync("authToken");
        var storedRefreshToken = await _localStorage.GetAsync("refreshToken");
        var stateAfterReload = await _sut.GetAuthenticationStateAsync();
        Assert.Multiple(() =>
        {
            Assert.That(storedToken, Is.Null);
            Assert.That(storedRefreshToken, Is.Null);
            Assert.That(_notifiedStates, Has.Count.EqualTo(1));
            Assert.That(_notifiedStates[0].User.Identity?.IsAuthenticated, Is.False);
            Assert.That(stateAfterReload.User.Identity?.IsAuthenticated, Is.False);
        });
    }

    // ===== Token accessors =====

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public async Task GetTokenAsync_And_GetRefreshTokenAsync_BlankStorage_ReturnNull(string? stored)
    {
        _localStorage.Seed("authToken", stored);
        _localStorage.Seed("refreshToken", stored);

        var token = await _sut.GetTokenAsync();
        var refreshToken = await _sut.GetRefreshTokenAsync();

        Assert.Multiple(() =>
        {
            Assert.That(token, Is.Null);
            Assert.That(refreshToken, Is.Null);
        });
    }

    [Test]
    public async Task GetTokenAsync_And_GetRefreshTokenAsync_ReturnTheStoredTokens()
    {
        _localStorage.Seed("authToken", "access-token");
        _localStorage.Seed("refreshToken", "refresh-token");

        var token = await _sut.GetTokenAsync();
        var refreshToken = await _sut.GetRefreshTokenAsync();

        Assert.Multiple(() =>
        {
            Assert.That(token, Is.EqualTo("access-token"));
            Assert.That(refreshToken, Is.EqualTo("refresh-token"));
        });
    }

    // The refresh path stores rotated tokens; LoginAsync (called next) is what notifies the new user.
    [Test]
    public async Task UpdateTokensAsync_ReplacesBothTokens_WithoutNotification()
    {
        _localStorage.Seed("authToken", "old-token");
        _localStorage.Seed("refreshToken", "old-refresh");

        await _sut.UpdateTokensAsync("new-token", "new-refresh");

        var token = await _sut.GetTokenAsync();
        var refreshToken = await _sut.GetRefreshTokenAsync();
        Assert.Multiple(() =>
        {
            Assert.That(token, Is.EqualTo("new-token"));
            Assert.That(refreshToken, Is.EqualTo("new-refresh"));
            Assert.That(_notifiedStates, Is.Empty);
        });
    }
}
