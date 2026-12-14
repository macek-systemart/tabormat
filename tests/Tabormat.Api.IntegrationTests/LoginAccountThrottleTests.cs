using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// Review P4-auth-extra / I4a-auth (strop účtu): distribuovaný útok z mnoha sítí (IPv6 /48 = 65 536 sítí /64) zámek
// sítě nezastaví. Dřív to byl jen Task.Delay (propustnost neomezoval a zpoždění dostal jen existující účet = časový
// oracle), pak „20 volně, dál jeden pokus za 10 s, známé sítě bez omezení“. Teď tvrdý strop: nejvýš 20 neúspěšných
// ověření hesla za 15 minut pro přihlašovací e-mail přes všechny sítě, zarezervovaných atomicky před BCryptem; nad
// stropem dostane každý pokus generickou 401 bez ověření hesla (i se správným heslem). Neexistující e-mail má stejný
// strop i odpověď. Cesta ven pro vlastníka e-mailu je reset hesla (smaže počítadla a síť, ze které proběhl, na 15 minut
// vyjme ze stropu účtu). Čas stojí (FakeTimeProvider), počty ověření hesla měří CountingPasswordHasher.
public class LoginAccountThrottleTests
{
    private const string WrongPassword = "Spatne-Heslo-123!";
    private const string GenericError = "{\"error\":\"Neplatný e-mail nebo heslo.\"}";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 21, 9, 0, 0, TimeSpan.Zero));
    private readonly CountingPasswordHasher _hasher = new();
    private TabormatApiFactory _factory = null!;
    private int _networkSequence;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory(configureServices: services =>
    {
        services.RemoveAll<TimeProvider>();
        services.AddSingleton<TimeProvider>(_time);
        services.RemoveAll<IPasswordHasher>();
        services.AddSingleton<IPasswordHasher>(_hasher);
    });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    [Test]
    public async Task Login_TwentyFailuresFromTwentyNetworks_TwentyFirstAttemptIsRefusedWithoutPasswordCheck_EvenWithTheRightPassword()
    {
        var victim = await RegisterVictimAsync();
        var checksBefore = _hasher.VerifyPasswordCalls;
        var dummyBefore = _hasher.DummyVerifyCalls;
        for (var i = 0; i < 20; i++)
        {
            var failed = await LoginAsync(victim, WrongPassword, NewNetwork());
            Assert.That(failed.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        }

        var twentyFirst = await LoginAsync(victim, Sessions.Password, NewNetwork());

        Assert.That(twentyFirst.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(await twentyFirst.Content.ReadAsStringAsync(), Is.EqualTo(GenericError));
        Assert.That(_hasher.VerifyPasswordCalls - checksBefore, Is.EqualTo(20), "21. pokus heslo neověřil");
        Assert.That(_hasher.DummyVerifyCalls - dummyBefore, Is.EqualTo(1), "jen ověření proti dummy hashi");
    }

    // Všechny pokusy naráz, každý z jiné sítě: strop sítě žádný nezastaví, strop účtu musí (rezervace je atomická).
    [Test]
    public async Task Login_ParallelAttemptsFromManyNetworks_AtMostTwentyPasswordChecks()
    {
        var victim = await RegisterVictimAsync();
        const int attempts = 60;
        var checksBefore = _hasher.VerifyPasswordCalls;
        var dummyBefore = _hasher.DummyVerifyCalls;

        var responses = await Task.WhenAll(Enumerable.Range(0, attempts)
            .Select(_ => LoginAsync(victim, WrongPassword, NewNetwork())));

        Assert.That(responses.Select(r => r.StatusCode), Is.All.EqualTo(HttpStatusCode.Unauthorized));
        var bodies = await Task.WhenAll(responses.Select(r => r.Content.ReadAsStringAsync()));
        Assert.That(bodies, Is.All.EqualTo(GenericError), "odmítnutý pokus odpovídá stejně jako špatné heslo");
        Assert.That(_hasher.VerifyPasswordCalls - checksBefore, Is.EqualTo(20));
        Assert.That(_hasher.DummyVerifyCalls - dummyBefore, Is.EqualTo(attempts - 20));
    }

    [Test]
    public async Task Login_AccountCap_LiftsWhenTheFifteenMinuteWindowExpires()
    {
        var victim = await RegisterVictimAsync();
        await ExhaustAccountAsync(victim);

        _time.Advance(TimeSpan.FromMinutes(15) - TimeSpan.FromSeconds(1));
        var stillCapped = await LoginAsync(victim, Sessions.Password, NewNetwork());
        _time.Advance(TimeSpan.FromSeconds(1));
        var afterWindow = await LoginAsync(victim, Sessions.Password, NewNetwork());

        Assert.That(stillCapped.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(afterWindow.StatusCode, Is.EqualTo(HttpStatusCode.OK), await afterWindow.Content.ReadAsStringAsync());
    }

    // Časový ani obsahový oracle: účet nad stropem (se správným heslem), neexistující e-mail a neexistující e-mail nad
    // stropem odpovídají stejně a s právě jedním ověřením BCryptem, bez čekání (čas stojí, Task.Delay by visel).
    [Test]
    public async Task Login_CappedAccountAndUnknownEmail_RespondIdenticallyWithOneBcryptCheckEach()
    {
        var victim = await RegisterVictimAsync();
        var unknown = Sessions.UniqueEmail("nobody");
        var cappedUnknown = Sessions.UniqueEmail("nobody");
        await ExhaustAccountAsync(victim);
        await ExhaustAccountAsync(cappedUnknown);

        foreach (var (email, password) in new[] { (victim, Sessions.Password), (unknown, WrongPassword), (cappedUnknown, WrongPassword) })
        {
            var bcryptBefore = _hasher.VerifyPasswordCalls + _hasher.DummyVerifyCalls;
            var response = await LoginAsync(email, password, NewNetwork());

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized), email);
            Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo(GenericError), email);
            Assert.That(_hasher.VerifyPasswordCalls + _hasher.DummyVerifyCalls - bcryptBefore, Is.EqualTo(1), email);
        }
    }

    // Neexistující e-mail má stejný strop jako účet: 20 neúspěchů, pak se nic dalšího nezapíše.
    [Test]
    public async Task Login_UnknownEmail_IsCappedAfterTwentyFailuresLikeAnAccount()
    {
        var email = Sessions.UniqueEmail("nobody");
        var key = LoginLockout.AccountKey(email);
        await ExhaustAccountAsync(email);

        var refused = await LoginAsync(email, WrongPassword, NewNetwork());

        Assert.That(await refused.Content.ReadAsStringAsync(), Is.EqualTo(GenericError));
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        Assert.That((await db.LoginAccountThrottles.AsNoTracking().SingleAsync(a => a.AccountKey == key)).FailureCount, Is.EqualTo(20));
        Assert.That(await db.LoginThrottles.CountAsync(t => t.AccountKey == key), Is.EqualTo(20), "odmítnutý pokus nezaloží řádek sítě");
    }

    // (c) Review I4a-auth#1: útok po resetu pokračuje a smazaný strop účtu znovu naplní během pár sekund (4 sítě × 5
    // pokusů), takže samotné smazání počítadel vlastníka dovnitř nepustí. Síť, ze které reset proběhl, je proto
    // na 15 minut vyjmutá ze stropu účtu (zámek sítě dál platí); ostatní sítě strop dál blokuje.
    [Test]
    public async Task ResetPassword_AttackContinuesAfterTheReset_OwnerLogsInFromTheResetNetworkOnly()
    {
        var victim = await RegisterVictimAsync();
        const string newPassword = "Nove-Heslo-Utok-123!";
        const string ownerNetwork = "198.51.100.81";
        await ExhaustAccountAsync(victim);
        await ResetPasswordAsync(victim, newPassword, ownerNetwork);
        await ExhaustAccountAsync(victim);

        var fromOwnerNetwork = await LoginAsync(victim, newPassword, ownerNetwork);
        var fromOtherNetwork = await LoginAsync(victim, newPassword, NewNetwork());

        Assert.That(fromOwnerNetwork.StatusCode, Is.EqualTo(HttpStatusCode.OK), await fromOwnerNetwork.Content.ReadAsStringAsync());
        Assert.That(fromOtherNetwork.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(await fromOtherNetwork.Content.ReadAsStringAsync(), Is.EqualTo(GenericError));
    }

    // Výjimka sítě po resetu platí 15 minut od resetu, pak síť vlastníka zase podléhá stropu účtu.
    [Test]
    public async Task ResetPassword_ExemptionOfTheResetNetwork_EndsFifteenMinutesAfterTheReset()
    {
        var victim = await RegisterVictimAsync();
        const string newPassword = "Nove-Heslo-Utok-456!";
        const string ownerNetwork = "198.51.100.82";
        await ResetPasswordAsync(victim, newPassword, ownerNetwork);

        _time.Advance(TimeSpan.FromMinutes(15) - TimeSpan.FromSeconds(1));
        await ExhaustAccountAsync(victim);
        var lastSecond = await LoginAsync(victim, newPassword, ownerNetwork);
        _time.Advance(TimeSpan.FromSeconds(1));
        var afterExemption = await LoginAsync(victim, newPassword, ownerNetwork);

        Assert.That(lastSecond.StatusCode, Is.EqualTo(HttpStatusCode.OK), await lastSecond.Content.ReadAsStringAsync());
        Assert.That(afterExemption.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(await afterExemption.Content.ReadAsStringAsync(), Is.EqualTo(GenericError));
    }

    // Sdílený účet pořadatele: víc lidí se přihlašuje z různých sítí (mobilní data). Úspěšné přihlášení vrátí svůj pokus
    // ze stropu účtu, takže strop vyčerpají jen neúspěšné pokusy a správné heslo na něj nenarazí.
    [Test]
    public async Task Login_ManySuccessfulLoginsFromNewNetworks_NeverHitTheAccountCap()
    {
        var account = await RegisterVictimAsync();

        for (var i = 0; i < 25; i++)
        {
            var login = await LoginAsync(account, Sessions.Password, NewNetwork());
            Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"přihlášení {i + 1}");
        }
    }

    // 19 neúspěchů + úspěch: úspěch svůj pokus vrátí, další špatné heslo se ještě ověří (20.), pak je strop plný.
    [Test]
    public async Task Login_SuccessRefundsItsReservation_OnlyFailuresFillTheCap()
    {
        var victim = await RegisterVictimAsync();
        for (var i = 0; i < 19; i++)
        {
            await LoginAsync(victim, WrongPassword, NewNetwork());
        }
        var success = await LoginAsync(victim, Sessions.Password, NewNetwork());
        Assert.That(success.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var checksBefore = _hasher.VerifyPasswordCalls;

        await LoginAsync(victim, WrongPassword, NewNetwork());
        var capped = await LoginAsync(victim, Sessions.Password, NewNetwork());

        Assert.That(_hasher.VerifyPasswordCalls - checksBefore, Is.EqualTo(1), "20. neúspěch se ještě ověřil, pak už nic");
        Assert.That(capped.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    /// <summary>
    /// Registrace bez přihlášení: strop účtu tak začíná od nuly a počty ověření hesla jsou přesné. E-mail se ověří kódem
    /// (D-059), který heslo neověřuje ani se nezapočítává do stropu.
    /// </summary>
    private async Task<string> RegisterVictimAsync()
    {
        var email = Sessions.UniqueEmail("victim");
        var response = await _factory.CreateClient().PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Email = email,
            Password = Sessions.Password,
            Role = UserRole.Parent,
        });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted), await response.Content.ReadAsStringAsync());
        await _factory.VerifyEmailAsync(email);
        return email;
    }

    /// <summary>Vyčerpá strop účtu: 20 neúspěšných pokusů, každý z jiné sítě.</summary>
    private async Task ExhaustAccountAsync(string email)
    {
        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => LoginAsync(email, WrongPassword, NewNetwork())));
        Assert.That(responses.Select(r => r.StatusCode), Is.All.EqualTo(HttpStatusCode.Unauthorized));
    }

    /// <summary>Forgot-password → odkaz z e-mailu → nové heslo, vše ze sítě <paramref name="clientIp"/>.</summary>
    private async Task ResetPasswordAsync(string email, string newPassword, string clientIp)
    {
        var client = CreateClient(clientIp);
        var token = await PasswordResetTests.RequestResetTokenAsync(_factory, client, email, expectedEmailCount: 1);
        var reset = await client.PostAsJsonAsync("/api/auth/reset-password",
            new ResetPasswordRequest { Token = token, NewPassword = newPassword });
        Assert.That(reset.StatusCode, Is.EqualTo(HttpStatusCode.OK), await reset.Content.ReadAsStringAsync());
    }

    /// <summary>Každé volání jiná IPv6 /64 (útočník s /48 jich má 65 536).</summary>
    private string NewNetwork() => $"2001:db8:48:{Interlocked.Increment(ref _networkSequence):x}::1";

    private HttpClient CreateClient(string clientIp)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add(TabormatApiFactory.ClientIpHeader, clientIp);
        // Zapomenuté čekání (Task.Delay nad zmrazeným časem) by jinak viselo do výchozích 100 s.
        client.Timeout = TimeSpan.FromSeconds(20);
        return client;
    }

    private Task<HttpResponseMessage> LoginAsync(string email, string password, string clientIp) =>
        CreateClient(clientIp).PostAsJsonAsync("/api/auth/login", new LoginRequest { Email = email, Password = password });
}
