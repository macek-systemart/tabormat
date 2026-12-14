using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.Tokens;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// Audit B2: (1) předložení už odvolaného refresh tokenu odvolá celou relaci (rodinu tokenů), (2) odvolání je podmíněný
// UPDATE, takže souběžná rotace téhož tokenu uspěje jen jednou, (3) access token nese razítko zabezpečení uživatele a
// po změně nebo resetu hesla přestane platit hned, ne až za hodinu.
public class AuthSessionHardeningTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    // Kradený token: útočník ho použije první a dostane vlastní řetěz tokenů, oběť pak pošle ten starý (už odvolaný).
    // Server to pozná: relace obou končí, ostatní přihlášení téhož uživatele ne.
    [Test]
    public async Task Refresh_ReplayOfARotatedToken_RevokesTheWholeSession_ButNotTheOtherSessionsOfTheUser()
    {
        var parent = await _factory.RegisterParentAsync();
        var session = await LoginRawAsync(parent.Email);
        var otherSession = await LoginRawAsync(parent.Email);

        var thiefFirst = await RefreshAsync(session.RefreshToken);
        var thiefSecond = await RefreshAsync(thiefFirst.RefreshToken!);

        Assert.That(thiefFirst.Status, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(thiefSecond.Status, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await RefreshAsync(session.RefreshToken)).Status, Is.EqualTo(HttpStatusCode.Unauthorized), "oběť předloží starý token");
        Assert.That((await RefreshAsync(thiefSecond.RefreshToken!)).Status, Is.EqualTo(HttpStatusCode.Unauthorized),
            "nejnovější token útočníka je po detekci odvolaný");
        Assert.That((await RefreshAsync(otherSession.RefreshToken)).Status, Is.EqualTo(HttpStatusCode.OK),
            "jiná relace téhož uživatele zůstává");
    }

    // Dvacet souběžných požadavků se stejným tokenem: uspěje právě jeden (podmíněný UPDATE … WHERE RevokedAt IS NULL),
    // ostatní prohrají a berou se jako opakované použití, takže po nich neplatí ani nový token vítěze.
    [Test]
    public async Task Refresh_ConcurrentRequestsWithTheSameToken_ExactlyOneSucceeds_AndTheSessionIsCutOff()
    {
        var parent = await _factory.RegisterParentAsync();
        var session = await LoginRawAsync(parent.Email);

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => RefreshAsync(session.RefreshToken))));

        var winners = results.Where(r => r.Status == HttpStatusCode.OK).ToList();
        Assert.That(winners, Has.Count.EqualTo(1), string.Join(", ", results.Select(r => (int)r.Status)));
        Assert.That(results.Where(r => r.Status != HttpStatusCode.OK).Select(r => r.Status), Has.All.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That((await RefreshAsync(winners[0].RefreshToken!)).Status, Is.EqualTo(HttpStatusCode.Unauthorized),
            "poražení jsou opakované použití: relace je odvolaná i s novým tokenem vítěze");
    }

    // Změna hesla otočí razítko zabezpečení: access token vydaný dřív (i ukradený z jiné relace) neprojde, token
    // z odpovědi změny hesla ano.
    [Test]
    public async Task ChangePassword_InvalidatesTheAccessTokensIssuedBefore()
    {
        var parent = await _factory.RegisterParentAsync();
        var current = await LoginRawAsync(parent.Email);
        var stolen = await LoginRawAsync(parent.Email);
        Assert.That(await MeAsync(stolen.Token), Is.EqualTo(HttpStatusCode.OK));

        var change = await BearerClient(current.Token).PostAsJsonAsync("/api/auth/change-password",
            new ChangePasswordRequest { CurrentPassword = Sessions.Password, NewPassword = "Zmenene-Heslo-123!" });
        Assert.That(change.StatusCode, Is.EqualTo(HttpStatusCode.OK), await change.Content.ReadAsStringAsync());
        var fresh = (await change.Content.ReadFromJsonAsync<LoginResponse>())!;

        Assert.That(await MeAsync(stolen.Token), Is.EqualTo(HttpStatusCode.Unauthorized), "ukradený access token po změně hesla");
        Assert.That(await MeAsync(current.Token), Is.EqualTo(HttpStatusCode.Unauthorized), "access token před změnou hesla");
        Assert.That(await MeAsync(fresh.Token), Is.EqualTo(HttpStatusCode.OK), "token z odpovědi změny hesla");
    }

    [Test]
    public async Task ResetPassword_InvalidatesTheAccessTokensIssuedBefore()
    {
        var parent = await _factory.RegisterParentAsync();
        var stolen = await LoginRawAsync(parent.Email);
        var client = _factory.CreateClient();
        var resetToken = await PasswordResetTests.RequestResetTokenAsync(_factory, client, parent.Email, expectedEmailCount: 1);
        Assert.That(await MeAsync(stolen.Token), Is.EqualTo(HttpStatusCode.OK));

        var reset = await client.PostAsJsonAsync("/api/auth/reset-password",
            new ResetPasswordRequest { Token = resetToken, NewPassword = "Resetovane-Heslo-123!" });
        Assert.That(reset.StatusCode, Is.EqualTo(HttpStatusCode.OK), await reset.Content.ReadAsStringAsync());

        Assert.That(await MeAsync(stolen.Token), Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(await MeAsync((await _factory.LoginAsync(parent.Email, "Resetovane-Heslo-123!")).Client), Is.EqualTo(HttpStatusCode.OK));
    }

    // Token podepsaný naším klíčem, ale s cizím razítkem, nebo bez razítka (vydaný před touto změnou), se odmítne:
    // klient s takovým tokenem ho obnoví přes refresh token a dostane nový s razítkem.
    [Test]
    public async Task AccessToken_WithAnotherStampOrWithoutOne_IsRejected()
    {
        var parent = await _factory.RegisterParentAsync();
        var valid = await LoginRawAsync(parent.Email);
        var jwt = _factory.Services.GetRequiredService<IOptions<JwtSettings>>().Value;
        string Mint(params Claim[] extra)
        {
            var claims = new List<Claim>
            {
                new(JwtRegisteredClaimNames.Sub, parent.UserId.ToString()),
                new(JwtRegisteredClaimNames.Email, parent.Email),
                new(ClaimTypes.Role, parent.Role),
            };
            claims.AddRange(extra);
            return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
                jwt.Issuer, jwt.Audience, claims, expires: DateTime.UtcNow.AddMinutes(5),
                signingCredentials: new SigningCredentials(
                    new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SecretKey)), SecurityAlgorithms.HmacSha256)));
        }

        var foreignStamp = Mint(new Claim("sstamp", Guid.NewGuid().ToString()));
        var noStamp = Mint();

        Assert.That(await MeAsync(valid.Token), Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await MeAsync(foreignStamp), Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(await MeAsync(noStamp), Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That((await RefreshAsync(valid.RefreshToken)).Token, Is.Not.Null.And.Not.Empty, "klient si nový access token vyžádá refreshem");
    }

    private async Task<LoginResponse> LoginRawAsync(string email)
    {
        var response = await _factory.CreateClient().PostAsJsonAsync("/api/auth/login",
            new LoginRequest { Email = email, Password = Sessions.Password });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
    }

    private async Task<RefreshResult> RefreshAsync(string refreshToken) => await RefreshAsync(_factory, refreshToken);

    internal static async Task<RefreshResult> RefreshAsync(TabormatApiFactory factory, string refreshToken)
    {
        var response = await factory.CreateClient().PostAsJsonAsync("/api/auth/refresh",
            new RefreshTokenRequest { RefreshToken = refreshToken });
        var body = response.StatusCode == HttpStatusCode.OK ? await response.Content.ReadFromJsonAsync<LoginResponse>() : null;
        return new RefreshResult(response.StatusCode, body?.RefreshToken, body?.Token);
    }

    private HttpClient BearerClient(string accessToken)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    private async Task<HttpStatusCode> MeAsync(string accessToken) => await MeAsync(BearerClient(accessToken));

    private static async Task<HttpStatusCode> MeAsync(HttpClient client) => (await client.GetAsync("/api/auth/me")).StatusCode;

    internal sealed record RefreshResult(HttpStatusCode Status, string? RefreshToken, string? Token);
}

// Absolutní strop relace: rotace posouvá platnost refresh tokenu o 7 dní, ale ne za 30 dní od přihlášení. Čas služeb
// řídí FakeTimeProvider (JWT používá skutečné hodiny, test volá jen /api/auth/refresh).
public class RefreshTokenSessionLifetimeTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero));
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory(timeProvider: _time);

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    [Test]
    public async Task Refresh_RotatingEverySixDays_StopsAtThirtyDaysAfterTheLogin()
    {
        var loginAt = _time.GetUtcNow().UtcDateTime;
        var parent = await _factory.RegisterParentAsync();
        var login = await _factory.CreateClient().PostAsJsonAsync("/api/auth/login",
            new LoginRequest { Email = parent.Email, Password = Sessions.Password });
        var refreshToken = (await login.Content.ReadFromJsonAsync<LoginResponse>())!.RefreshToken;
        var tokenHash = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(refreshToken)));

        for (var day = 6; day <= 24; day += 6)
        {
            _time.Advance(TimeSpan.FromDays(6));
            var rotated = await AuthSessionHardeningTests.RefreshAsync(_factory, refreshToken);
            Assert.That(rotated.Status, Is.EqualTo(HttpStatusCode.OK), $"den {day}");
            refreshToken = rotated.RefreshToken!;
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
            var familyId = await db.RefreshTokens.Where(t => t.TokenHash == tokenHash).Select(t => t.FamilyId).SingleAsync();
            var chain = await db.RefreshTokens.AsNoTracking().Where(t => t.FamilyId == familyId).OrderBy(t => t.CreatedAt).ToListAsync();
            Assert.That(chain, Has.Count.EqualTo(5), "přihlášení a čtyři rotace v jedné relaci");
            Assert.That(chain.Select(t => t.SessionExpiresAt).Distinct().Single(), Is.EqualTo(loginAt.AddDays(30)));
            Assert.That(chain[^1].ExpiresAt, Is.EqualTo(loginAt.AddDays(30)), "token ze dne 24 by sám platil do dne 31, strop ho zkrátí");
        }

        _time.Advance(TimeSpan.FromDays(6));
        var afterTheCap = await AuthSessionHardeningTests.RefreshAsync(_factory, refreshToken);
        Assert.That(afterTheCap.Status, Is.EqualTo(HttpStatusCode.Unauthorized), "den 30: strop relace");
    }
}
