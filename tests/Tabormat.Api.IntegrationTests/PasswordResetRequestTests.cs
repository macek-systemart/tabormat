using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.Services;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// security#12 / I4a-auth: forgot-password šel do fronty v paměti (Channel na 1000 položek, jeden čtenář). Žádosti
// přijaté před restartem nebo nasazením se ztratily a plná fronta žádost tiše zahodila, uživatel přesto dostal 200
// „odeslali jsme odkaz“. Teď se každá žádost (existující i neexistující e-mail, stejná práce = stejná doba odezvy)
// v rámci požadavku uloží do PasswordResetRequests; token a e-mail vytvoří na pozadí PasswordResetRequestProcessor,
// jen pro existující účet, v jedné transakci s označením žádosti. Neuloženou žádost API nepotvrdí.
public class PasswordResetRequestTests
{
    private const string Confirmation = "{\"message\":\"Pokud účet existuje, odeslali jsme odkaz na reset hesla.\"}";
    private static readonly DateTimeOffset Start = new(2026, 10, 21, 10, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(Start);
    private TabormatApiFactory _factory = null!;

    /// <summary>Background zpracování neběží (test volá procesor sám), e-maily jdou do skutečného outboxu.</summary>
    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory(configureServices: services =>
    {
        services.RemoveAll<TimeProvider>();
        services.AddSingleton<TimeProvider>(_time);
        RemoveResetBackgroundService(services);
        services.RemoveAll<IEmailQueueService>();
        services.AddScoped<IEmailQueueService, OutboxEmailQueueService>();
    });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    [Test]
    public async Task ForgotPassword_StoresEveryRequestBeforeResponding_ExistingAndUnknownEmailAlike()
    {
        var parent = await _factory.RegisterParentAsync();
        var unknown = Sessions.UniqueEmail("nobody");

        var existingResponse = await ForgotPasswordAsync(parent.Email);
        var unknownResponse = await ForgotPasswordAsync(unknown);

        foreach (var (response, email) in new[] { (existingResponse, parent.Email), (unknownResponse, unknown) })
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), email);
            Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo(Confirmation), email);
            var request = (await RequestsForAsync(email)).Single();
            Assert.That(request.RequestedAt, Is.EqualTo(Now), email);
            Assert.That(request.NextAttemptAt, Is.EqualTo(Now), email);
            Assert.That(request.AttemptCount, Is.Zero, email);
            Assert.That(request.ProcessedAt, Is.Null, "token a e-mail vznikají až na pozadí");
        }
        Assert.That(await TokenCountAsync(parent.UserId), Is.Zero);
        Assert.That(await OutboxEmailsToAsync(parent.Email), Is.Empty);
    }

    // B-193: anyone can ask for the reset of somebody else's password again and again, from many IP addresses; at most three requests of an address are
    // taken an hour, counted when they come (whether the account exists or not), and the one over the limit answers exactly like the others.
    [Test]
    public async Task ForgotPassword_MoreThanThreeRequestsOfAnAddressInAnHour_AnswerTheSame_ButOnlyThreeAreStored()
    {
        var parent = await _factory.RegisterParentAsync();
        var unknown = Sessions.UniqueEmail("nobody");

        foreach (var email in new[] { parent.Email, unknown })
        {
            for (var i = 0; i < AccountMailLimiter.PerHour + 2; i++)
            {
                var response = await ForgotPasswordAsync(email);
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), email);
                Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo(Confirmation), email);
            }

            Assert.That(await RequestsForAsync(email), Has.Count.EqualTo(AccountMailLimiter.PerHour), email);
        }

        _time.Advance(TimeSpan.FromHours(1));
        await ForgotPasswordAsync(parent.Email);
        Assert.That(await RequestsForAsync(parent.Email), Has.Count.EqualTo(AccountMailLimiter.PerHour + 1), "an hour later the address may ask again");
    }

    [Test]
    public async Task Processor_ExistingAccount_CreatesTokenAndOutboxEmail_AndMarksTheRequestProcessed()
    {
        var parent = await _factory.RegisterParentAsync();
        await ForgotPasswordAsync(parent.Email);

        await DrainAsync(_factory);

        Assert.That((await RequestsForAsync(parent.Email)).Single().ProcessedAt, Is.EqualTo(Now));
        Assert.That(await TokenCountAsync(parent.UserId), Is.EqualTo(1));
        var email = (await OutboxEmailsToAsync(parent.Email)).Single();
        Assert.That(email.TemplateCode, Is.EqualTo("password-reset"));
        Assert.That(email.Body, Does.Contain("http://localhost:15081/auth/reset-password#token="));
        Assert.That(AccountEmailHeader.Of(email.Body), Is.EqualTo(await AccountEmailHeader.ExpectedAsync(_factory.Services)));
    }

    [Test]
    public async Task Processor_UnknownEmail_MarksTheRequestProcessedAndSendsNothing()
    {
        var unknown = Sessions.UniqueEmail("nobody");
        await ForgotPasswordAsync(unknown);

        await DrainAsync(_factory);

        Assert.That((await RequestsForAsync(unknown)).Single().ProcessedAt, Is.EqualTo(Now));
        Assert.That(await OutboxEmailsToAsync(unknown), Is.Empty);
    }

    // Žádost se zpracuje jen jednou: druhé kolo už nic nevytvoří.
    [Test]
    public async Task Processor_ProcessedRequest_IsNotProcessedAgain()
    {
        var parent = await _factory.RegisterParentAsync();
        await ForgotPasswordAsync(parent.Email);
        await DrainAsync(_factory);

        await DrainAsync(_factory);

        Assert.That(await TokenCountAsync(parent.UserId), Is.EqualTo(1));
        Assert.That(await OutboxEmailsToAsync(parent.Email), Has.Count.EqualTo(1));
    }

    // Žádost starší než platnost odkazu (24 h) se už nezpracuje; retence ji smaže.
    [Test]
    public async Task Processor_RequestOlderThanTwentyFourHours_IsNotProcessed()
    {
        var parent = await _factory.RegisterParentAsync();
        await SeedRequestAsync(parent.Email, requestedAt: Now.AddHours(-24), processedAt: null);
        var fresh = Sessions.UniqueEmail("nobody");
        await SeedRequestAsync(fresh, requestedAt: Now.AddHours(-24).AddSeconds(1), processedAt: null);

        await DrainAsync(_factory);

        Assert.That((await RequestsForAsync(parent.Email)).Single().ProcessedAt, Is.Null);
        Assert.That(await OutboxEmailsToAsync(parent.Email), Is.Empty);
        Assert.That((await RequestsForAsync(fresh)).Single().ProcessedAt, Is.EqualTo(Now), "o sekundu mladší se zpracuje");
    }

    [Test]
    public async Task DataRetention_PurgesProcessedAndExpiredRequests_KeepsPendingOnes()
    {
        var processed = Sessions.UniqueEmail("processed");
        var expired = Sessions.UniqueEmail("expired");
        var pending = Sessions.UniqueEmail("pending");
        await SeedRequestAsync(processed, requestedAt: Now.AddMinutes(-2), processedAt: Now.AddMinutes(-1));
        await SeedRequestAsync(expired, requestedAt: Now.AddHours(-24), processedAt: null);
        await SeedRequestAsync(pending, requestedAt: Now.AddHours(-23), processedAt: null);

        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IDataRetentionService>().PurgeExpiredAsync();
        }

        Assert.That(await RequestsForAsync(processed), Is.Empty);
        Assert.That(await RequestsForAsync(expired), Is.Empty);
        Assert.That(await RequestsForAsync(pending), Has.Count.EqualTo(1));
    }

    // Delší e-mail žádný účet mít nemůže (Users.Email má 256 znaků) a do tabulky žádostí se nevejde: 400, ne 503.
    [Test]
    public async Task ForgotPassword_EmailLongerThan256Characters_IsRejectedAsInvalid()
    {
        var email = new string('a', 243) + "@tabormat.test";
        Assert.That(email, Has.Length.EqualTo(257));

        var response = await ForgotPasswordAsync(email);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(problem.RootElement.GetProperty("errors").GetProperty("Email")[0].GetString(),
            Is.EqualTo("E-mail může mít maximálně 256 znaků"));
    }

    internal static void RemoveResetBackgroundService(IServiceCollection services)
    {
        var descriptor = services.Single(d => d.ServiceType == typeof(IHostedService) &&
                                              d.ImplementationType == typeof(PasswordResetRequestBackgroundService));
        services.Remove(descriptor);
    }

    /// <summary>Zpracuje všechny splatné žádosti (i cizí z jiných testů), jako to dělá background služba.</summary>
    internal static async Task DrainAsync(TabormatApiFactory factory)
    {
        for (var round = 0; round < 1000; round++)
        {
            using var scope = factory.Services.CreateScope();
            if (!await scope.ServiceProvider.GetRequiredService<IPasswordResetRequestProcessor>().ProcessNextAsync(CancellationToken.None))
            {
                return;
            }
        }
        Assert.Fail("Zpracování žádostí neskončilo.");
    }

    /// <summary>
    /// Počká, až budou všechny žádosti pro e-mail zpracované, tj. token je v DB. RecordingEmailQueue zachytí e-mail
    /// ještě před commitem transakce zpracování (skutečný outbox odešle až zapsaný e-mail), proto se token z e-mailu
    /// smí použít až po tomhle.
    /// </summary>
    internal static async Task WaitUntilProcessedAsync(TabormatApiFactory factory, string email)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (true)
        {
            var requests = await RequestsForAsync(factory, email);
            if (requests.Count > 0 && requests.All(r => r.ProcessedAt is not null))
            {
                return;
            }
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail($"Žádosti o reset hesla pro {email} se nezpracovaly.");
            }
            await Task.Delay(25);
        }
    }

    internal static async Task<List<PasswordResetRequest>> RequestsForAsync(TabormatApiFactory factory, string email)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<TabormatDbContext>().PasswordResetRequests
            .AsNoTracking().Where(r => r.Email == email).ToListAsync();
    }

    private Task<List<PasswordResetRequest>> RequestsForAsync(string email) => RequestsForAsync(_factory, email);

    private Task<HttpResponseMessage> ForgotPasswordAsync(string email) =>
        _factory.CreateClient().PostAsJsonAsync("/api/auth/forgot-password", new ForgotPasswordRequest { Email = email });

    private async Task SeedRequestAsync(string email, DateTime requestedAt, DateTime? processedAt)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        db.PasswordResetRequests.Add(new PasswordResetRequest
        {
            Id = Guid.NewGuid(), Email = email, RequestedAt = requestedAt, NextAttemptAt = requestedAt, ProcessedAt = processedAt,
        });
        await db.SaveChangesAsync();
    }

    private async Task<int> TokenCountAsync(Guid userId)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<TabormatDbContext>().PasswordResetTokens.CountAsync(t => t.UserId == userId);
    }

    private async Task<List<EmailMessage>> OutboxEmailsToAsync(string email)
    {
        using var scope = _factory.Services.CreateScope();
        var payloads = await scope.ServiceProvider.GetRequiredService<TabormatDbContext>().EmailOutboxMessages
            .AsNoTracking().Select(m => m.Payload).ToListAsync();
        return payloads.Select(p => JsonSerializer.Deserialize<EmailMessage>(p)!).Where(m => m.To == email).ToList();
    }
}

// Zpracování, které selže (tady nejde zařadit e-mail), nenechá token bez e-mailu (transakce se vrátí), zkusí to znovu
// po 1, 2, 3 a 4 minutách a po 5. pokusu žádost vzdá.
public class PasswordResetRequestRetryTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 21, 11, 0, 0, TimeSpan.Zero));
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory(configureServices: services =>
    {
        services.RemoveAll<TimeProvider>();
        services.AddSingleton<TimeProvider>(_time);
        PasswordResetRequestTests.RemoveResetBackgroundService(services);
        services.RemoveAll<IEmailQueueService>();
        // Resolved after the factory exists: the registration e-mail of the seeded parent goes to its recording queue.
        services.AddSingleton<IEmailQueueService>(_ => new FailingEmailQueue(_factory.EmailQueue));
    });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    [Test]
    public async Task Processor_EmailCannotBeQueued_RollsBackTheTokenRetriesWithBackoffAndGivesUpAfterFiveAttempts()
    {
        var parent = await _factory.RegisterParentAsync();
        var response = await _factory.CreateClient().PostAsJsonAsync("/api/auth/forgot-password",
            new ForgotPasswordRequest { Email = parent.Email });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            await PasswordResetRequestTests.DrainAsync(_factory);
            var request = await SingleRequestAsync(parent.Email);
            Assert.That(request.AttemptCount, Is.EqualTo(attempt));
            Assert.That(request.ProcessedAt, Is.Null);
            Assert.That(request.NextAttemptAt, Is.EqualTo(Now + TimeSpan.FromMinutes(attempt)), $"pokus {attempt}");
            Assert.That(await TokenCountAsync(parent.UserId), Is.Zero, "token bez e-mailu se neuloží");

            _time.Advance(TimeSpan.FromMinutes(attempt) - TimeSpan.FromSeconds(1));
            await PasswordResetRequestTests.DrainAsync(_factory);
            Assert.That((await SingleRequestAsync(parent.Email)).AttemptCount, Is.EqualTo(attempt), "před dalším pokusem nic");
            _time.Advance(TimeSpan.FromSeconds(1));
        }

        await PasswordResetRequestTests.DrainAsync(_factory);

        var givenUp = await SingleRequestAsync(parent.Email);
        Assert.That(givenUp.AttemptCount, Is.EqualTo(5));
        Assert.That(givenUp.ProcessedAt, Is.EqualTo(Now));
        Assert.That(await TokenCountAsync(parent.UserId), Is.Zero);
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    private async Task<PasswordResetRequest> SingleRequestAsync(string email) =>
        (await PasswordResetRequestTests.RequestsForAsync(_factory, email)).Single();

    private async Task<int> TokenCountAsync(Guid userId)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<TabormatDbContext>().PasswordResetTokens.CountAsync(t => t.UserId == userId);
    }

    /// <summary>
    /// The outbox is down for the reset e-mail this test is about. The code of the seeded parent's registration (D-059) is
    /// not part of the scenario and is recorded, so the session helper can verify the account.
    /// </summary>
    private sealed class FailingEmailQueue(RecordingEmailQueue registrationEmails) : IEmailQueueService
    {
        public Task<bool> PublishEmailAsync(EmailMessage message, CancellationToken cancellationToken = default) =>
            RecordingEmailQueue.RegistrationTemplates.Contains(message.TemplateCode)
                ? registrationEmails.PublishEmailAsync(message, cancellationToken)
                : throw new InvalidOperationException("Outbox není dostupný.");
    }
}

// Žádost přijatá před restartem (nebo nasazením) se neztratí: e-mail odešle až nová instance API.
public class PasswordResetRequestRestartTests
{
    [Test]
    public async Task ForgotPassword_AcceptedBeforeRestart_IsSentByTheNextInstance()
    {
        string email;
        var unknown = Sessions.UniqueEmail("nobody");
        using (var before = new TabormatApiFactory(configureServices: PasswordResetRequestTests.RemoveResetBackgroundService))
        {
            var parent = await before.RegisterParentAsync();
            email = parent.Email;
            var client = before.CreateClient();
            foreach (var address in new[] { email, unknown })
            {
                var response = await client.PostAsJsonAsync("/api/auth/forgot-password", new ForgotPasswordRequest { Email = address });
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            }
            Assert.That(before.EmailQueue.EmailsTo(email), Is.Empty, "první instance skončila dřív, než žádost zpracovala");
        }

        using var after = new TabormatApiFactory();
        _ = after.Services; // start: the background service processes the stored requests right away

        var message = await after.EmailQueue.WaitForEmailAsync(email);
        Assert.That(message.TemplateCode, Is.EqualTo("password-reset"));
        await PasswordResetRequestTests.WaitUntilProcessedAsync(after, unknown);
        Assert.That(after.EmailQueue.EmailsTo(unknown), Is.Empty);
    }
}

// Neuloženou žádost API nepotvrdí (dřív plná fronta žádost zahodila a odpověď byla přesto 200).
public class PasswordResetRequestStoreFailureTests
{
    [Test]
    public async Task ForgotPassword_RequestCannotBeStored_Returns503WithoutConfirmation()
    {
        using var factory = new TabormatApiFactory(configureServices: services =>
        {
            services.RemoveAll<IPasswordResetRequestStore>();
            services.AddScoped<IPasswordResetRequestStore, FailingStore>();
        });

        var response = await factory.CreateClient().PostAsJsonAsync("/api/auth/forgot-password",
            new ForgotPasswordRequest { Email = Sessions.UniqueEmail("parent") });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
        Assert.That(await response.Content.ReadAsStringAsync(),
            Is.EqualTo("{\"error\":\"Žádost o reset hesla se nepodařilo přijmout. Zkuste to prosím za chvíli znovu.\"}"));
    }

    private sealed class FailingStore : IPasswordResetRequestStore
    {
        public Task AddAsync(string email, CancellationToken cancellationToken = default) =>
            throw new DbUpdateException("Databáze není dostupná.");
    }
}
