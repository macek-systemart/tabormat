using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// Regrese (security#6): změna ani reset hesla neodvolaly refresh tokeny. Ukradená session (refresh token) tak
// přežila změnu hesla a rotací se dala prodlužovat neomezeně.
public class RefreshTokenRevocationTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    // Změna hesla odvolá všechny ostatní sessions (i ukradenou), aktuální session ale nekončí: odpověď nese nový pár
    // tokenů, který frontend uloží místo starého. Dřív se odvolal i refresh token aktuální session a uživatel do
    // 60 minut (expirace access tokenu) bez varování vypadl uprostřed práce.
    [Test]
    public async Task ChangePassword_RevokesOtherSessions_AndReturnsFreshTokensForCurrentSession()
    {
        var parent = await _factory.RegisterParentAsync();
        var current = await LoginRawAsync(parent.Email, Sessions.Password);
        var stolen = await LoginRawAsync(parent.Email, Sessions.Password);
        var bystander = await _factory.RegisterParentAsync();
        var bystanderLogin = await LoginRawAsync(bystander.Email, Sessions.Password);
        var currentClient = BearerClient(current.Token);

        var change = await currentClient.PostAsJsonAsync("/api/auth/change-password",
            new ChangePasswordRequest { CurrentPassword = Sessions.Password, NewPassword = "Zmenene-Heslo-123!" });
        Assert.That(change.StatusCode, Is.EqualTo(HttpStatusCode.OK), await change.Content.ReadAsStringAsync());
        var fresh = (await change.Content.ReadFromJsonAsync<LoginResponse>())!;

        Assert.That(fresh.UserId, Is.EqualTo(parent.UserId));
        Assert.That(fresh.Token, Is.Not.Empty);
        Assert.That(fresh.RefreshToken, Is.Not.Empty.And.Not.EqualTo(current.RefreshToken));
        Assert.That(await RefreshAsync(stolen.RefreshToken), Is.EqualTo(HttpStatusCode.Unauthorized), "jiná session");
        Assert.That(await RefreshAsync(current.RefreshToken), Is.EqualTo(HttpStatusCode.Unauthorized),
            "starý refresh token aktuální session nahradil nový");
        Assert.That(await RefreshAsync(bystanderLogin.RefreshToken), Is.EqualTo(HttpStatusCode.OK),
            "refresh tokeny jiných uživatelů zůstávají platné");
        Assert.That((await BearerClient(fresh.Token).GetAsync("/api/auth/me")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await RefreshAsync(fresh.RefreshToken), Is.EqualTo(HttpStatusCode.OK), "aktuální session pokračuje");
        await _factory.LoginAsync(parent.Email, "Zmenene-Heslo-123!");
    }

    [Test]
    public async Task ChangePassword_WrongCurrentPassword_KeepsAllSessions()
    {
        var parent = await _factory.RegisterParentAsync();
        var current = await LoginRawAsync(parent.Email, Sessions.Password);

        var change = await BearerClient(current.Token).PostAsJsonAsync("/api/auth/change-password",
            new ChangePasswordRequest { CurrentPassword = "Spatne-Heslo-123!", NewPassword = "Zmenene-Heslo-123!" });

        Assert.That(change.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await RefreshAsync(current.RefreshToken), Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task ResetPassword_RevokesAllRefreshTokensOfUser()
    {
        var parent = await _factory.RegisterParentAsync();
        var stolen = await LoginRawAsync(parent.Email, Sessions.Password);
        var client = _factory.CreateClient();
        var token = await PasswordResetTests.RequestResetTokenAsync(_factory, client, parent.Email, expectedEmailCount: 1);

        var reset = await client.PostAsJsonAsync("/api/auth/reset-password",
            new ResetPasswordRequest { Token = token, NewPassword = "Resetovane-Heslo-123!" });
        Assert.That(reset.StatusCode, Is.EqualTo(HttpStatusCode.OK), await reset.Content.ReadAsStringAsync());

        Assert.That(await RefreshAsync(stolen.RefreshToken), Is.EqualTo(HttpStatusCode.Unauthorized));
        await _factory.LoginAsync(parent.Email, "Resetovane-Heslo-123!");
    }

    private async Task<LoginResponse> LoginRawAsync(string email, string password)
    {
        var response = await _factory.CreateClient().PostAsJsonAsync("/api/auth/login",
            new LoginRequest { Email = email, Password = password });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
    }

    private HttpClient BearerClient(string accessToken)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    private async Task<HttpStatusCode> RefreshAsync(string refreshToken)
    {
        var response = await _factory.CreateClient().PostAsJsonAsync("/api/auth/refresh",
            new RefreshTokenRequest { RefreshToken = refreshToken });
        return response.StatusCode;
    }
}
