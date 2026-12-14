using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// P4-auth-extra / I4a-auth: zámek přihlášení pro dvojici (přihlašovací e-mail, síť klienta). Po 5 neúspěšných pokusech
// během 15 minut se přihlášení k e-mailu z dané sítě (IPv4 adresa, IPv6 /64) na 15 minut zamkne; heslo se pak
// neověřuje ani správné. Review: přihlašovací e-maily pořadatelů jsou prakticky veřejné, zámek celého účtu dovolil
// komukoli trvale zamykat cizí účty — zámek sítě útočníka oběť z jiné sítě neblokuje. Počítá se podle normalizovaného
// e-mailu, i neexistujícího (stejná cesta i odpověď jako u účtu). Úspěch vynuluje svou síť, reset hesla všechny.
// Čas stojí na pevném okamžiku (FakeTimeProvider), posouvá ho jen test.
public class LoginLockoutTests
{
    private const string WrongPassword = "Spatne-Heslo-123!";
    private const string GenericError = "{\"error\":\"Neplatný e-mail nebo heslo.\"}";
    private static readonly DateTimeOffset Start = new(2026, 10, 21, 8, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(Start);
    private readonly CountingPasswordHasher _hasher = new();
    private TabormatApiFactory _factory = null!;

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

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    [Test]
    public async Task Login_AttackerNetworkExhaustsItsFiveAttempts_VictimFromAnotherNetworkStillLogsIn()
    {
        var victim = await _factory.RegisterParentAsync();
        var checksBefore = _hasher.VerifyPasswordCalls;
        for (var i = 0; i < 5; i++)
        {
            var failed = await LoginAsync(victim.Email, WrongPassword, "203.0.113.66");
            Assert.That(failed.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        }

        var fromAttackerNetwork = await LoginAsync(victim.Email, Sessions.Password, "203.0.113.66");
        Assert.That(_hasher.VerifyPasswordCalls - checksBefore, Is.EqualTo(5), "zamčená síť heslo neověřuje");
        var fromVictimNetwork = await LoginAsync(victim.Email, Sessions.Password, "198.51.100.77");

        Assert.That(fromAttackerNetwork.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized), "síť útočníka je zamčená i pro správné heslo");
        Assert.That(await fromAttackerNetwork.Content.ReadAsStringAsync(), Is.EqualTo(GenericError));
        Assert.That(fromVictimNetwork.StatusCode, Is.EqualTo(HttpStatusCode.OK), await fromVictimNetwork.Content.ReadAsStringAsync());
    }

    [Test]
    public async Task Login_LockedNetwork_StaysLockedForFifteenMinutes_ThenAcceptsTheRightPassword()
    {
        var parent = await _factory.RegisterParentAsync();
        for (var i = 0; i < 5; i++)
        {
            await LoginAsync(parent.Email, WrongPassword, "203.0.113.70");
        }

        _time.Advance(TimeSpan.FromMinutes(15) - TimeSpan.FromSeconds(1));
        var stillLocked = await LoginAsync(parent.Email, Sessions.Password, "203.0.113.70");
        _time.Advance(TimeSpan.FromSeconds(1));
        var unlocked = await LoginAsync(parent.Email, Sessions.Password, "203.0.113.70");

        Assert.That(stillLocked.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(unlocked.StatusCode, Is.EqualTo(HttpStatusCode.OK), await unlocked.Content.ReadAsStringAsync());
    }

    // Opakované zamykání: útočník po vypršení zámku zamkne znovu jen svou síť.
    [Test]
    public async Task Login_RepeatedLockingFromAttackerNetwork_NeverBlocksVictimNetwork()
    {
        var victim = await _factory.RegisterParentAsync();

        for (var round = 0; round < 3; round++)
        {
            for (var i = 0; i < 6; i++)
            {
                await LoginAsync(victim.Email, WrongPassword, "203.0.113.67");
            }
            var fromVictimNetwork = await LoginAsync(victim.Email, Sessions.Password, "198.51.100.78");
            Assert.That(fromVictimNetwork.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"kolo {round}");
            _time.Advance(TimeSpan.FromMinutes(15));
        }
    }

    // IPv6 klient ovládá celou /64: rotace adres v ní zámek neobejde, jiná /64 je jiná síť.
    [Test]
    public async Task Login_Ipv6AttackerRotatingWithinSlash64_IsLockedAsOneNetwork()
    {
        var victim = await _factory.RegisterParentAsync();
        for (var i = 0; i < 5; i++)
        {
            await LoginAsync(victim.Email, WrongPassword, $"2001:db8:66:1::{i + 1}");
        }

        var rotated = await LoginAsync(victim.Email, Sessions.Password, "2001:db8:66:1:ffff::99");
        var otherPrefix = await LoginAsync(victim.Email, Sessions.Password, "2001:db8:66:2::1");

        Assert.That(rotated.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(otherPrefix.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    // Klíčem je normalizovaný e-mail: velká písmena ani mezery kolem zámek neobejdou.
    [Test]
    public async Task Login_EmailWrittenDifferently_CountsTowardsTheSameNetworkLock()
    {
        var parent = await _factory.RegisterParentAsync();
        var variants = new[] { parent.Email.ToUpperInvariant(), $"  {parent.Email} ", $" {parent.Email.ToUpperInvariant()}" };
        for (var i = 0; i < 5; i++)
        {
            await LoginAsync(variants[i % variants.Length], WrongPassword, "203.0.113.71");
        }

        var exactEmail = await LoginAsync(parent.Email, Sessions.Password, "203.0.113.71");

        Assert.That(exactEmail.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task Login_SuccessfulLogin_ResetsAttemptCounterOfItsNetwork()
    {
        var parent = await _factory.RegisterParentAsync();

        for (var round = 0; round < 2; round++)
        {
            for (var i = 0; i < 4; i++)
            {
                await LoginAsync(parent.Email, WrongPassword, "203.0.113.72");
            }
            var success = await LoginAsync(parent.Email, Sessions.Password, "203.0.113.72");
            Assert.That(success.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"kolo {round}");
        }
    }

    // Neexistující e-mail jde stejnou cestou jako účet: stejné počítadlo, stejný zámek, stejná odpověď.
    [Test]
    public async Task Login_UnknownEmail_IsCountedAndLockedPerNetworkLikeAnAccount()
    {
        var email = Sessions.UniqueEmail("nobody");
        var key = LoginLockout.AccountKey(email);
        for (var i = 0; i < 5; i++)
        {
            await LoginAsync(email, WrongPassword, "203.0.113.73");
        }
        var dummyBefore = _hasher.DummyVerifyCalls;

        var locked = await LoginAsync(email, WrongPassword, "203.0.113.73");

        Assert.That(await locked.Content.ReadAsStringAsync(), Is.EqualTo(GenericError));
        Assert.That(_hasher.DummyVerifyCalls - dummyBefore, Is.EqualTo(1));
        var network = await LoadNetworkAsync(key, "203.0.113.73");
        Assert.That(network.FailureCount, Is.EqualTo(5), "odmítnutý pokus nic nezapíše");
        Assert.That(network.LockedUntil, Is.EqualTo(Now + TimeSpan.FromMinutes(15)));
        Assert.That((await LoadAccountAsync(key))!.FailureCount, Is.EqualTo(5));
    }

    [Test]
    public async Task Login_UnknownEmailAndExistingAccount_RespondIdentically_FreshAndLocked()
    {
        var parent = await _factory.RegisterParentAsync();
        var unknown = Sessions.UniqueEmail("nobody");

        var existingFresh = await LoginAsync(parent.Email, WrongPassword, "203.0.113.74");
        var unknownFresh = await LoginAsync(unknown, WrongPassword, "203.0.113.74");
        for (var i = 0; i < 4; i++)
        {
            await LoginAsync(parent.Email, WrongPassword, "203.0.113.74");
            await LoginAsync(unknown, WrongPassword, "203.0.113.74");
        }
        var existingLocked = await LoginAsync(parent.Email, Sessions.Password, "203.0.113.74");
        var unknownLocked = await LoginAsync(unknown, Sessions.Password, "203.0.113.74");

        foreach (var response in new[] { existingFresh, unknownFresh, existingLocked, unknownLocked })
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo(GenericError));
        }
    }

    [Test]
    public async Task ResetPassword_UnlocksAllLockedNetworksAndClearsTheAccountCounters()
    {
        var parent = await _factory.RegisterParentAsync();
        var key = LoginLockout.AccountKey(parent.Email);
        foreach (var network in new[] { "203.0.113.68", "203.0.113.69" })
        {
            for (var i = 0; i < 5; i++)
            {
                await LoginAsync(parent.Email, WrongPassword, network);
            }
        }
        var client = _factory.CreateClient();
        var token = await PasswordResetTests.RequestResetTokenAsync(_factory, client, parent.Email, expectedEmailCount: 1);

        var reset = await client.PostAsJsonAsync("/api/auth/reset-password",
            new ResetPasswordRequest { Token = token, NewPassword = "Odemcene-Heslo-123!" });

        Assert.That(reset.StatusCode, Is.EqualTo(HttpStatusCode.OK), await reset.Content.ReadAsStringAsync());
        Assert.That(await CountNetworksAsync(key), Is.Zero);
        Assert.That(await LoadAccountAsync(key), Is.Null);
        foreach (var network in new[] { "203.0.113.68", "203.0.113.69" })
        {
            var login = await LoginAsync(parent.Email, "Odemcene-Heslo-123!", network);
            Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.OK), network);
        }
    }

    // Souběžné pokusy z jedné sítě nesmí projít víc ověřeními hesla, než je limit: rezervace je atomický
    // INSERT … ON CONFLICT DO UPDATE a PostgreSQL souběžné zápisy téhož klíče serializuje.
    [Test]
    public async Task TryReserveFailure_ConcurrentAttemptsFromOneNetwork_ExactlyFiveAreReserved()
    {
        var key = NewKey();

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => ReserveAsync(key, "192.0.2.1", Now))));

        Assert.That(results.Count(reserved => reserved), Is.EqualTo(5));
        var network = await LoadNetworkAsync(key, "192.0.2.1");
        Assert.That(network.FailureCount, Is.EqualTo(5));
        Assert.That(network.LockedUntil, Is.EqualTo(Now + TimeSpan.FromMinutes(15)));
        Assert.That((await LoadAccountAsync(key))!.FailureCount, Is.EqualTo(5), "odmítnuté pokusy strop účtu nečerpají");
    }

    // Zamčená síť, která dál bombarduje, nečerpá strop účtu: odmítnutý pokus se celý vrátí (transakce).
    [Test]
    public async Task TryReserveFailure_LockedNetworkKeepsTrying_ConsumesNothingFromTheAccountCap()
    {
        var key = NewKey();
        for (var i = 0; i < 5 + 30; i++)
        {
            await ReserveAsync(key, "192.0.2.27", Now);
        }

        Assert.That((await LoadNetworkAsync(key, "192.0.2.27")).FailureCount, Is.EqualTo(5));
        Assert.That((await LoadAccountAsync(key))!.FailureCount, Is.EqualTo(5));
        Assert.That(await ReserveAsync(key, "192.0.2.28", Now), Is.True, "jiná síť zamčená není");
    }

    [Test]
    public async Task TryReserveFailure_OtherNetworksAreCountedSeparately()
    {
        var key = NewKey();
        for (var i = 0; i < 5; i++)
        {
            Assert.That(await ReserveAsync(key, "192.0.2.2", Now), Is.True);
        }

        Assert.That(await ReserveAsync(key, "192.0.2.2", Now), Is.False, "síť útočníka je zamčená");
        Assert.That(await ReserveAsync(key, "192.0.2.3", Now), Is.True, "jiná síť zamčená není");
        Assert.That(await ReserveAsync(NewKey(), "192.0.2.2", Now), Is.True, "jiný e-mail ze stejné sítě zamčený není");
    }

    [Test]
    public async Task TryReserveFailure_LockExpires_NewWindowStartsFromOne()
    {
        var key = NewKey();
        var start = Now;
        for (var i = 0; i < 5; i++)
        {
            Assert.That(await ReserveAsync(key, "192.0.2.4", start), Is.True, $"pokus {i + 1}");
        }
        Assert.That(await ReserveAsync(key, "192.0.2.4", start.AddMinutes(15).AddSeconds(-1)), Is.False, "síť je zamčená");
        Assert.That(await ReserveAsync(key, "192.0.2.4", start.AddMinutes(15)), Is.True, "zámek vypršel");

        var network = await LoadNetworkAsync(key, "192.0.2.4");
        Assert.That(network.FailureCount, Is.EqualTo(1));
        Assert.That(network.WindowStart, Is.EqualTo(start.AddMinutes(15)));
        Assert.That(network.LockedUntil, Is.Null);
    }

    [Test]
    public async Task TryReserveFailure_FailuresOutsideTheWindow_DoNotAccumulate()
    {
        var key = NewKey();
        var start = Now;
        for (var i = 0; i < 4; i++)
        {
            Assert.That(await ReserveAsync(key, "192.0.2.5", start), Is.True);
        }
        // Okno 15 min od prvního pokusu vypršelo: počítá se znovu od 1, síť se nezamkne.
        Assert.That(await ReserveAsync(key, "192.0.2.5", start.AddMinutes(15)), Is.True);
        Assert.That(await ReserveAsync(key, "192.0.2.5", start.AddMinutes(16)), Is.True);

        var network = await LoadNetworkAsync(key, "192.0.2.5");
        Assert.That(network.FailureCount, Is.EqualTo(2));
        Assert.That(network.LockedUntil, Is.Null);
    }

    [Test]
    public async Task RecordSuccess_ResetsOnlyItsNetworkAndRefundsOneAccountFailure()
    {
        var key = NewKey();
        for (var i = 0; i < 5; i++)
        {
            await ReserveAsync(key, "192.0.2.9", Now);
        }
        await ReserveAsync(key, "192.0.2.10", Now);

        await WithThrottlesAsync(repository => repository.RecordSuccessAsync(key, "192.0.2.9"));

        Assert.That(await ListNetworksAsync(key), Is.EqualTo(new[] { "192.0.2.10" }), "zámek i pokusy sítě 192.0.2.9 jsou pryč");
        Assert.That((await LoadNetworkAsync(key, "192.0.2.10")).FailureCount, Is.EqualTo(1));
        Assert.That((await LoadAccountAsync(key))!.FailureCount, Is.EqualTo(5), "úspěch vrátí jen svůj pokus, strop nenuluje");
        Assert.That(await ReserveAsync(key, "192.0.2.9", Now), Is.True);
    }

    [Test]
    public async Task RecordSuccess_NeverRefundsBelowZero()
    {
        var key = NewKey();
        await ReserveAsync(key, "192.0.2.11", Now);

        await WithThrottlesAsync(repository => repository.RecordSuccessAsync(key, "192.0.2.11"));
        await WithThrottlesAsync(repository => repository.RecordSuccessAsync(key, "192.0.2.11"));

        Assert.That((await LoadAccountAsync(key))!.FailureCount, Is.Zero);
    }

    [Test]
    public async Task Clear_RemovesAllNetworksAndTheAccountCapOfThatEmailOnly()
    {
        var key = NewKey();
        var otherKey = NewKey();
        for (var i = 0; i < 5; i++)
        {
            await ReserveAsync(key, "192.0.2.12", Now);
        }
        await ReserveAsync(key, "192.0.2.13", Now);
        await ReserveAsync(otherKey, "192.0.2.12", Now);

        await WithThrottlesAsync(repository => repository.ClearAsync(key));

        Assert.That(await CountNetworksAsync(key), Is.Zero);
        Assert.That(await LoadAccountAsync(key), Is.Null);
        Assert.That(await CountNetworksAsync(otherKey), Is.EqualTo(1));
        Assert.That((await LoadAccountAsync(otherKey))!.FailureCount, Is.EqualTo(1));
        Assert.That(await ReserveAsync(key, "192.0.2.12", Now), Is.True);
    }

    // Review I4a-auth#1: výjimka po resetu pustí přes plný strop účtu jen svou síť a jen do zámku sítě (5 pokusů).
    // Její pokusy se do stropu počítají, takže úspěch (RecordSuccess) vrací jen to, co si zarezervoval.
    [Test]
    public async Task TryReserveFailure_ResetGrant_ExemptsOnlyItsNetworkFromTheAccountCap_NotFromItsNetworkLock()
    {
        var key = NewKey();
        for (var network = 0; network < 4; network++)
        {
            for (var i = 0; i < 5; i++)
            {
                Assert.That(await ReserveAsync(key, $"192.0.2.{50 + network}", Now), Is.True);
            }
        }
        await WithThrottlesAsync(repository => repository.GrantAfterResetAsync(key, "192.0.2.60", Now));

        Assert.That(await ReserveAsync(key, "192.0.2.61", Now), Is.False, "jiná síť: strop účtu je plný");
        for (var i = 0; i < 5; i++)
        {
            Assert.That(await ReserveAsync(key, "192.0.2.60", Now), Is.True, $"síť s výjimkou, pokus {i + 1}");
        }
        Assert.That(await ReserveAsync(key, "192.0.2.60", Now), Is.False, "zámek sítě platí i s výjimkou");
        Assert.That((await LoadAccountAsync(key))!.FailureCount, Is.EqualTo(25));
        Assert.That(await CountNetworksAsync(key), Is.EqualTo(5), "odmítnutá síť 192.0.2.61 nic nezapsala");
    }

    [Test]
    public async Task GrantAfterReset_RepeatedReset_ExtendsTheExemptionOfThatNetworkOnly()
    {
        var key = NewKey();
        var otherKey = NewKey();
        await WithThrottlesAsync(repository => repository.GrantAfterResetAsync(key, "192.0.2.62", Now));
        await WithThrottlesAsync(repository => repository.GrantAfterResetAsync(key, "192.0.2.62", Now.AddMinutes(10)));
        await WithThrottlesAsync(repository => repository.GrantAfterResetAsync(otherKey, "192.0.2.62", Now));

        await WithDbAsync(async db =>
        {
            var grants = await db.LoginResetGrants.AsNoTracking()
                .Where(g => g.AccountKey == key || g.AccountKey == otherKey).ToListAsync();
            Assert.That(grants.Single(g => g.AccountKey == key).ExpiresAt, Is.EqualTo(Now.AddMinutes(25)));
            Assert.That(grants.Single(g => g.AccountKey == otherKey).ExpiresAt, Is.EqualTo(Now.AddMinutes(15)));
        });
    }

    [Test]
    public async Task DataRetention_PurgesExpiredResetGrants_KeepsLiveOnes()
    {
        var now = Now;
        var key = NewKey();
        await WithDbAsync(async db =>
        {
            db.LoginResetGrants.AddRange(
                new LoginResetGrant { AccountKey = key, ClientNetwork = "192.0.2.70", ExpiresAt = now.AddSeconds(-1) },
                new LoginResetGrant { AccountKey = key, ClientNetwork = "192.0.2.71", ExpiresAt = now },
                new LoginResetGrant { AccountKey = key, ClientNetwork = "192.0.2.72", ExpiresAt = now.AddSeconds(1) });
            await db.SaveChangesAsync();
        });

        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IDataRetentionService>().PurgeExpiredAsync();
        }

        await WithDbAsync(async db => Assert.That(
            await db.LoginResetGrants.Where(g => g.AccountKey == key).Select(g => g.ClientNetwork).ToListAsync(),
            Is.EqualTo(new[] { "192.0.2.72" })));
    }

    // (f) Prošlé záznamy nic neblokují a nesou síť klienta: maže je denní retence. Okno končí přesně po 15 minutách
    // (stejně jako při rezervaci, kdy se od té chvíle počítá znovu od 1); platný zámek záznam drží.
    [Test]
    public async Task DataRetention_PurgesThrottlesWithExpiredWindowAndLock_KeepsActiveOnes()
    {
        var now = Now;
        var key = NewKey();
        LoginThrottle Network(string network, double windowStartMinutesAgo, double? lockedForMinutes) => new()
        {
            AccountKey = key, ClientNetwork = network, FailureCount = 3,
            WindowStart = now.AddMinutes(-windowStartMinutesAgo),
            LockedUntil = lockedForMinutes is null ? null : now.AddMinutes(lockedForMinutes.Value),
        };
        var expiredKey = NewKey();
        var activeKey = NewKey();
        var boundaryKey = NewKey();
        await WithDbAsync(async db =>
        {
            db.LoginThrottles.AddRange(
                Network("192.0.2.40", 16, null),          // prošlé okno, bez zámku → smazat
                Network("192.0.2.41", 15, null),          // okno končí právě teď → smazat
                Network("192.0.2.42", 31, -1),            // prošlé okno i zámek → smazat
                Network("192.0.2.43", 16, 1),             // prošlé okno, platný zámek → nechat
                Network("192.0.2.44", 14, null));         // běžící okno → nechat
            db.LoginAccountThrottles.AddRange(
                new LoginAccountThrottle { AccountKey = expiredKey, FailureCount = 20, WindowStart = now.AddMinutes(-16) },
                new LoginAccountThrottle { AccountKey = boundaryKey, FailureCount = 20, WindowStart = now.AddMinutes(-15) },
                new LoginAccountThrottle { AccountKey = activeKey, FailureCount = 20, WindowStart = now.AddMinutes(-14) });
            await db.SaveChangesAsync();
        });

        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IDataRetentionService>().PurgeExpiredAsync();
        }

        Assert.That(await ListNetworksAsync(key), Is.EqualTo(new[] { "192.0.2.43", "192.0.2.44" }));
        Assert.That(await LoadAccountAsync(expiredKey), Is.Null);
        Assert.That(await LoadAccountAsync(boundaryKey), Is.Null);
        Assert.That(await LoadAccountAsync(activeKey), Is.Not.Null);
    }

    private static string NewKey() => LoginLockout.AccountKey(Sessions.UniqueEmail("lockout"));

    private async Task<bool> ReserveAsync(string key, string clientNetwork, DateTime now)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ILoginThrottleRepository>()
            .TryReserveFailureAsync(key, clientNetwork, now);
    }

    private async Task WithThrottlesAsync(Func<ILoginThrottleRepository, Task> action)
    {
        using var scope = _factory.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<ILoginThrottleRepository>());
    }

    private async Task WithDbAsync(Func<TabormatDbContext, Task> action)
    {
        using var scope = _factory.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<TabormatDbContext>());
    }

    private async Task<LoginThrottle> LoadNetworkAsync(string key, string clientNetwork)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        return await db.LoginThrottles.AsNoTracking().SingleAsync(t => t.AccountKey == key && t.ClientNetwork == clientNetwork);
    }

    private async Task<LoginAccountThrottle?> LoadAccountAsync(string key)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        return await db.LoginAccountThrottles.AsNoTracking().SingleOrDefaultAsync(a => a.AccountKey == key);
    }

    private async Task<List<string>> ListNetworksAsync(string key)
    {
        using var scope = _factory.Services.CreateScope();
        var networks = await scope.ServiceProvider.GetRequiredService<TabormatDbContext>().LoginThrottles
            .Where(t => t.AccountKey == key).Select(t => t.ClientNetwork).ToListAsync();
        return networks.Order(StringComparer.Ordinal).ToList();
    }

    private async Task<int> CountNetworksAsync(string key)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<TabormatDbContext>().LoginThrottles.CountAsync(t => t.AccountKey == key);
    }

    private Task<HttpResponseMessage> LoginAsync(string email, string password, string clientIp)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add(TabormatApiFactory.ClientIpHeader, clientIp);
        return client.PostAsJsonAsync("/api/auth/login", new LoginRequest { Email = email, Password = password });
    }
}
