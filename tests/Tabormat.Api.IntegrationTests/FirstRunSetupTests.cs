using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.Versioning;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Serilog.Core;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.IntegrationTests.Mcp;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// The first-run setup through the real API on PostgreSQL: it is open only while the instance has no organizer, nothing is created or sent
/// before the setup token is right, a server that does not deliver the code creates nothing, the right code creates the organization, the verified
/// owner and the verified own SMTP in one transaction, two setups that finish at once create one organization, and the token is made, kept and retired.
/// Every host has an empty database of its own with Instance:AllowMultipleOrganizers off (the real rule, not the switch of the other tests); a stub
/// stands in for the connection to the SMTP server and records the code it was asked to send.
/// </summary>
public class FirstRunSetupTests
{
    private const string FailingHost = "smtp.fail.example";
    private const string Password = "Silne-heslo-majitele-1!";
    private const string SmtpPassword = "Heslo-k-serveru-1!";

    private readonly List<SetupHost> _hosts = [];

    [TearDown]
    public async Task TearDown()
    {
        foreach (var host in _hosts)
        {
            host.Factory.Dispose();
        }

        foreach (var database in _hosts.Select(h => h.Database).Distinct())
        {
            await database.DisposeAsync();
        }

        _hosts.Clear();
    }

    private sealed record SetupHost(TabormatApiFactory Factory, StubTester Tester, IsolatedDatabase Database)
    {
        public string ConnectionString => Database.ConnectionString;

        public string TokenFile => Path.Combine(Factory.DataPath, SetupTokenStore.FileName);

        public Task<HttpResponseMessage> SendCodeAsync(SetupSendCodeRequest request) => Factory.CreateClient().PostAsJsonAsync("/api/setup/smtp-test", request);

        public Task<HttpResponseMessage> CompleteAsync(string email, string code, string token = TabormatApiFactory.SetupToken) =>
            Factory.CreateClient().PostAsJsonAsync("/api/setup/complete", new SetupCompleteRequest { SetupToken = token, OwnerEmail = email, Code = code });

        public async Task<bool> IsAvailableAsync()
        {
            var response = await Factory.CreateClient().GetAsync("/api/setup/status");
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), "the status is never an error");
            return (await response.Content.ReadFromJsonAsync<SetupStatusResponse>())!.Available;
        }

        /// <summary>Sends the code and returns the one the stub server was asked to deliver.</summary>
        public async Task<string> SendAndReadCodeAsync(SetupSendCodeRequest request)
        {
            var response = await SendCodeAsync(request);
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.ErrorAsync());
            Assert.That((await response.Content.ReadFromJsonAsync<SetupSendCodeResponse>())!.Success, Is.True);
            return Tester.CodeFor(request.OwnerEmail);
        }
    }

    // The empty database of a host: its migrations run when the host starts. A database that is given is shared with the host that made it (a restart).
    // A sink gets every log event of the host.
    private SetupHost NewHost(
        Dictionary<string, string?>? overrides = null, IsolatedDatabase? database = null, ILogEventSink? sink = null, Action<IServiceCollection>? services = null)
    {
        database ??= new IsolatedDatabase("first_run");
        var tester = new StubTester();
        var config = new Dictionary<string, string?>
        {
            [database.Setting.Key] = database.Setting.Value,
            ["Instance:AllowMultipleOrganizers"] = "false",
        };
        foreach (var (key, value) in overrides ?? [])
        {
            config[key] = value;
        }

        var factory = new TabormatApiFactory(config, collection =>
        {
            collection.Replace(ServiceDescriptor.Singleton<IOwnSmtpTester>(tester));
            collection.Replace(ServiceDescriptor.Singleton<IMailHostResolver>(new PublicResolver()));
            if (sink is not null)
            {
                collection.AddSingleton(sink);
            }

            services?.Invoke(collection);
        });
        var host = new SetupHost(factory, tester, database);
        _hosts.Add(host);
        return host;
    }

    /// <summary>The test of the connection without a connection: it fails for one host and keeps what it was asked to send.</summary>
    private sealed class StubTester : IOwnSmtpTester
    {
        public ConcurrentQueue<OwnSmtpTestRequest> Requests { get; } = new();

        public Task<OwnSmtpTestResult> TestAsync(OwnSmtpTestRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Enqueue(request);
            return Task.FromResult(request.Host == FailingHost ? OwnSmtpTestResult.Failed(EmailEventCategories.AuthenticationFailed) : OwnSmtpTestResult.Passed);
        }

        public string CodeFor(string email) =>
            Requests.Last(r => string.Equals(r.Recipient, email, StringComparison.OrdinalIgnoreCase)).VerificationCode!;
    }

    /// <summary>Holds the first count of organizers after <see cref="Arm"/> once it has its answer, until the test releases it: a request parked right after its check of the open setup.</summary>
    private sealed class CountGate
    {
        private int _armed;

        public TaskCompletionSource Parked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Released { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Arm() => Volatile.Write(ref _armed, 1);

        public async Task PassAsync()
        {
            if (Interlocked.Exchange(ref _armed, 0) == 1)
            {
                Parked.SetResult();
                await Released.Task;
            }
        }
    }

    /// <summary>The repository of the organizers with the count held by a <see cref="CountGate"/>; everything else as it is.</summary>
    private sealed class GatedOrganizers(IOrganizerRepository inner, CountGate gate) : IOrganizerRepository
    {
        public async Task<int> CountAllAsync(CancellationToken cancellationToken = default)
        {
            var count = await inner.CountAllAsync(cancellationToken);
            await gate.PassAsync();
            return count;
        }

        public Task<Organizer?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) => inner.GetByIdAsync(id, cancellationToken);

        public Task<Organizer?> GetByIdWithUserAsync(Guid id, CancellationToken cancellationToken = default) => inner.GetByIdWithUserAsync(id, cancellationToken);

        public Task<Organizer?> GetByIdWithLegalTextsAsync(Guid id, CancellationToken cancellationToken = default) => inner.GetByIdWithLegalTextsAsync(id, cancellationToken);

        public Task<Organizer?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken = default) => inner.GetByUserIdAsync(userId, cancellationToken);

        public Task<bool> ExistsByUserIdAsync(Guid userId, CancellationToken cancellationToken = default) => inner.ExistsByUserIdAsync(userId, cancellationToken);

        public Task<OrganizerMember?> GetActiveMemberAsync(Guid userId, CancellationToken cancellationToken = default) => inner.GetActiveMemberAsync(userId, cancellationToken);

        public Task<Organizer?> GetInstanceOrganizerAsync(CancellationToken cancellationToken = default) => inner.GetInstanceOrganizerAsync(cancellationToken);

        public Task<OrganizerPrivacyPolicy?> GetRegistrationPolicyAsync(CancellationToken cancellationToken = default) => inner.GetRegistrationPolicyAsync(cancellationToken);

        public Task<Organizer?> GetOnlyAsync(CancellationToken cancellationToken = default) => inner.GetOnlyAsync(cancellationToken);

        public Task LockForSetupAsync(CancellationToken cancellationToken = default) => inner.LockForSetupAsync(cancellationToken);

        public Task<Organizer> AddAsync(Organizer organizer, CancellationToken cancellationToken = default) => inner.AddAsync(organizer, cancellationToken);

        public void Remove(Organizer organizer) => inner.Remove(organizer);

        public Task SaveChangesAsync(CancellationToken cancellationToken = default) => inner.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Every name resolves to a public address, except one that names a private network.</summary>
    private sealed class PublicResolver : IMailHostResolver
    {
        public Task<IReadOnlyList<System.Net.IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<System.Net.IPAddress>>(
                [host.StartsWith("internal.", StringComparison.Ordinal) ? System.Net.IPAddress.Parse("10.0.0.5") : System.Net.IPAddress.Parse("93.184.216.34")]);
    }

    private static SetupSendCodeRequest Wizard(string? email = null, string token = TabormatApiFactory.SetupToken, string host = "smtp.orlici.example") => new()
    {
        SetupToken = token,
        OrganizationName = "Orlíci Jihlava z. s.",
        ICO = "12345678",
        Street = "Hlavní 1",
        City = "Jihlava",
        PostalCode = "586 01",
        OwnerEmail = email ?? Sessions.UniqueEmail("owner"),
        Password = Password,
        SmtpHost = host,
        SmtpPort = 587,
        SmtpSecurity = OwnSmtpSecurity.StartTls,
        SmtpUsername = "tabor@orlici.example",
        SmtpPassword = SmtpPassword,
        FromEmail = "tabor@orlici.example",
        FromName = "Tábor Slunce"
    };

    private static Task<int> CountAsync(SetupHost host, string? email = null) =>
        host.Factory.WithDbAsync(db => email is null ? db.Organizers.CountAsync() : db.Users.CountAsync(u => u.Email == email));

    // ==================== status ====================

    [Test]
    public async Task Status_OfAnInstanceWithoutAnOrganizer_IsAvailable_AndSaysNothingElse()
    {
        var host = NewHost();

        var response = await host.Factory.CreateClient().GetAsync("/api/setup/status");

        Assert.Multiple(async () =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await response.Content.ReadAsStringAsync()).Replace(" ", ""), Is.EqualTo("{\"available\":true}"));
        });
    }

    // ==================== the token ====================

    [Test]
    public async Task WithoutTheToken_NothingIsCreatedOrSent()
    {
        var host = NewHost();
        var request = Wizard();

        var withoutToken = await host.Factory.CreateClient().PostAsJsonAsync("/api/setup/smtp-test", new { request.OwnerEmail, request.Password, request.OrganizationName });
        var completeWithoutToken = await host.Factory.CreateClient().PostAsJsonAsync("/api/setup/complete", new { request.OwnerEmail, Code = "123456" });

        Assert.Multiple(async () =>
        {
            Assert.That(withoutToken.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(completeWithoutToken.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(host.Tester.Requests, Is.Empty, "nothing was sent");
            Assert.That(await CountAsync(host), Is.Zero);
            Assert.That(await CountAsync(host, request.OwnerEmail), Is.Zero);
        });
    }

    [Test]
    public async Task WithAWrongToken_NothingIsCreatedOrSent_ForEitherStep()
    {
        var host = NewHost();
        var request = Wizard(token: "spatny-token-0123456789");
        var email = request.OwnerEmail;
        var code = await host.SendAndReadCodeAsync(Wizard(email));
        host.Tester.Requests.Clear();

        var send = await host.SendCodeAsync(request);
        var complete = await host.CompleteAsync(email, code, token: "spatny-token-0123456789");

        Assert.Multiple(async () =>
        {
            Assert.That(send.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(await send.ErrorAsync(), Is.EqualTo(SetupService.TokenMessage));
            Assert.That(complete.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), "the right code is no use without the token");
            Assert.That(host.Tester.Requests, Is.Empty, "nothing was sent");
            Assert.That(await CountAsync(host), Is.Zero);
            Assert.That(await CountAsync(host, email), Is.Zero);
        });
    }

    // ==================== sending the code ====================

    [Test]
    public async Task SendCode_SendsTheCodeThroughTheNewServer_AndNeverReturnsIt()
    {
        var host = NewHost();
        var request = Wizard();

        var response = await host.SendCodeAsync(request);
        var body = await response.Content.ReadAsStringAsync();

        var sent = host.Tester.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);
            Assert.That(sent.VerificationCode, Does.Match(@"^\d{6}$"));
            Assert.That(sent.Recipient, Is.EqualTo(request.OwnerEmail));
            Assert.That((sent.Host, sent.Port, sent.Security), Is.EqualTo((request.SmtpHost, 587, OwnSmtpSecurity.StartTls)));
            Assert.That((sent.Username, sent.Password), Is.EqualTo(("tabor@orlici.example", SmtpPassword)));
            Assert.That(sent.FromEmail, Is.EqualTo("tabor@orlici.example"));
            Assert.That(body, Does.Not.Contain(sent.VerificationCode), "the code reaches only the owner's mailbox");
            Assert.That(body, Does.Not.Contain(SmtpPassword));
        });
    }

    [Test]
    public async Task SendCode_ServerThatDoesNotDeliver_CreatesNothing_AndThereIsNoCodeToEnter()
    {
        var host = NewHost();
        var request = Wizard(host: FailingHost);

        var response = await host.SendCodeAsync(request);
        var result = await response.Content.ReadFromJsonAsync<SetupSendCodeResponse>();
        var complete = await host.CompleteAsync(request.OwnerEmail, "123456");

        Assert.Multiple(async () =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(result!.Success, Is.False);
            Assert.That(result.Category, Is.EqualTo(EmailEventCategories.AuthenticationFailed));
            Assert.That(complete.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await complete.ErrorAsync(), Is.EqualTo(SetupService.NoCodeMessage));
            Assert.That(await CountAsync(host), Is.Zero);
            Assert.That(await CountAsync(host, request.OwnerEmail), Is.Zero);
            Assert.That(await host.IsAvailableAsync(), Is.True, "the setup stays open for another try");
        });
    }

    // The limits of the request are those of the columns: a value the column cannot hold must fail at the first step, not on the insert after the code was spent.
    [TestCase("organization name of 121 characters", 121, null, null)]
    [TestCase("organization name of one character", 1, null, null)]
    [TestCase("street of 121 characters", null, 121, null)]
    [TestCase("city of 61 characters", null, null, 61)]
    public async Task SendCode_ValueThatTheColumnCannotHold_IsRefusedBeforeAnythingIsSent(string _, int? nameLength, int? streetLength, int? cityLength)
    {
        var host = NewHost();
        var request = Wizard();
        if (nameLength is { } n) request.OrganizationName = new string('N', n);
        if (streetLength is { } s) request.Street = new string('S', s);
        if (cityLength is { } c) request.City = new string('C', c);

        var response = await host.SendCodeAsync(request);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(host.Tester.Requests, Is.Empty, "no code was sent");
        });
    }

    [Test]
    public async Task Complete_TheLongestValuesTheColumnsHold_CreateTheInstance()
    {
        var host = NewHost();
        var request = Wizard();
        request.OrganizationName = new string('N', 120);
        request.Street = new string('S', 120);
        request.City = new string('C', 60);
        request.PostalCode = new string('1', 20);
        request.ICO = "12345678";
        request.FromName = new string('F', 120);
        var code = await host.SendAndReadCodeAsync(request);

        var response = await host.CompleteAsync(request.OwnerEmail, code);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.ErrorAsync());
        var (name, billingName, city) = await host.Factory.WithDbAsync(async db =>
        {
            var organizer = await db.Organizers.SingleAsync();
            var billing = await db.OrganizerBillingInfos.SingleAsync(b => b.OrganizerId == organizer.Id);
            return (organizer.OrganizationName, billing.BillingName, billing.City);
        });
        Assert.Multiple(() =>
        {
            Assert.That(name, Has.Length.EqualTo(120));
            Assert.That(billingName, Has.Length.EqualTo(120));
            Assert.That(city, Has.Length.EqualTo(60));
        });
    }

    [Test]
    public async Task SendCode_HostOfAPrivateNetwork_IsRefusedByTheGuard_AndNothingIsSent()
    {
        var host = NewHost();

        var response = await host.SendCodeAsync(Wizard(host: "internal.example.test"));

        Assert.Multiple(async () =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await response.ErrorAsync(), Is.EqualTo(MailHostRejectionTexts.For(MailHostRejection.AddressNotAllowed)));
            Assert.That(host.Tester.Requests, Is.Empty);
        });
    }

    [Test]
    public async Task SendCode_EmailThatHasAnAccount_IsAConflict()
    {
        // Nobody registers before the setup, but an account can be there (a restored database without an organizer, a hand-made one).
        var host = NewHost();
        var email = Sessions.UniqueEmail("parent");
        await host.Factory.WithDbAsync(async db =>
        {
            db.Users.Add(new User
            {
                Id = Guid.NewGuid(), Email = email, PasswordHash = "not-a-hash", Role = UserRole.Parent,
                EmailVerifiedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        });

        var response = await host.SendCodeAsync(Wizard(email));

        Assert.Multiple(async () =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(await response.ErrorAsync(), Is.EqualTo(SetupService.EmailTakenMessage));
            Assert.That(host.Tester.Requests, Is.Empty);
        });
    }

    [Test]
    public async Task Complete_WrongCode_IsRefused_AndCreatesNothing()
    {
        var host = NewHost();
        var request = Wizard();
        var code = await host.SendAndReadCodeAsync(request);

        var response = await host.CompleteAsync(request.OwnerEmail, code == "000000" ? "000001" : "000000");

        Assert.Multiple(async () =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await response.ErrorAsync(), Is.EqualTo(SetupService.WrongCodeMessage));
            Assert.That(await CountAsync(host), Is.Zero);
        });
    }

    // ==================== the right code ====================

    [Test]
    public async Task Complete_CreatesTheOrganizationTheVerifiedOwnerAndTheVerifiedOwnSmtp_AndSignsTheOwnerIn()
    {
        var host = NewHost();
        var request = Wizard();
        var code = await host.SendAndReadCodeAsync(request);

        var response = await host.CompleteAsync(request.OwnerEmail, code);
        var login = await response.Content.ReadFromJsonAsync<LoginResponse>();

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.ErrorAsync());
        var (user, organizer, billing, mail, sessions) = await host.Factory.WithDbAsync(async db =>
        {
            var user = await db.Users.SingleAsync(u => u.Email == request.OwnerEmail);
            var organizer = await db.Organizers.SingleAsync();
            return (user, organizer,
                await db.OrganizerBillingInfos.SingleAsync(b => b.OrganizerId == organizer.Id),
                await db.OrganizerMailSettings.SingleAsync(m => m.OrganizerId == organizer.Id),
                await db.RefreshTokens.CountAsync(t => t.UserId == user.Id));
        });
        var secrets = host.Factory.Services.GetRequiredService<ISecretProtector>();
        Assert.Multiple(() =>
        {
            Assert.That(user.Role, Is.EqualTo(UserRole.Organizer));
            Assert.That(user.EmailVerifiedAt, Is.Not.Null, "the code proved the address");
            Assert.That(user.PasswordHash, Is.Not.EqualTo(Password).And.StartWith("$2"));
            Assert.That(organizer.UserId, Is.EqualTo(user.Id));
            Assert.That(organizer.OrganizationName, Is.EqualTo("Orlíci Jihlava z. s."));
            Assert.That(organizer.ContactEmail, Is.EqualTo(request.OwnerEmail));
            Assert.That((billing.BillingName, billing.ICO, billing.Street, billing.City, billing.PostalCode),
                Is.EqualTo(("Orlíci Jihlava z. s.", "12345678", "Hlavní 1", "Jihlava", "586 01")));
            Assert.That(mail.VerifiedAt, Is.Not.Null, "the code came through the server");
            Assert.That((mail.Host, mail.Port, mail.Security, mail.Username, mail.OwnFromEmail),
                Is.EqualTo((request.SmtpHost, 587, OwnSmtpSecurity.StartTls, "tabor@orlici.example", "tabor@orlici.example")));
            Assert.That(mail.PasswordCipher, Is.Not.EqualTo(SmtpPassword));
            Assert.That(secrets.Decrypt(mail.PasswordCipher!), Is.EqualTo(SmtpPassword));
            Assert.That(OrganizerMailSettingsRules.UsesOwnSmtp(mail), Is.True);
            Assert.That(sessions, Is.EqualTo(1));
            Assert.That(login!.Role, Is.EqualTo(UserRole.Organizer));
            Assert.That(login.OrganizerId, Is.EqualTo(organizer.Id));
        });

        // Signed in: the token is a session, and the password is the one of the wizard.
        var client = host.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.Token);
        Assert.That((await client.GetAsync("/api/auth/me")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var signIn = await host.Factory.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest { Email = request.OwnerEmail, Password = Password });
        Assert.That(signIn.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task Complete_NormalizesTheOwnerEmail()
    {
        var host = NewHost();
        var email = Sessions.UniqueEmail("owner");
        Assert.That((await host.SendCodeAsync(Wizard($"  {email.ToUpperInvariant()} "))).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var code = host.Tester.Requests.Single().VerificationCode!;
        Assert.That(host.Tester.Requests.Single().Recipient, Is.EqualTo(email), "the code goes to the normalized address");

        var response = await host.CompleteAsync($" {email.ToUpperInvariant()}", code);

        Assert.Multiple(async () =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.ErrorAsync());
            Assert.That(await CountAsync(host, email), Is.EqualTo(1));
        });
    }

    // After the completion the setup does not exist: the status says so with a 200, everything else is a 404, whatever the token and the code are,
    // and the page of the registration of an organizer stays closed as well.
    [Test]
    public async Task AfterTheCompletion_TheSetupIsClosed()
    {
        var host = NewHost();
        var request = Wizard();
        var code = await host.SendAndReadCodeAsync(request);
        Assert.That(await host.IsAvailableAsync(), Is.True);
        Assert.That((await host.CompleteAsync(request.OwnerEmail, code)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        host.Tester.Requests.Clear();

        var available = await host.IsAvailableAsync();
        var send = await host.SendCodeAsync(Wizard());
        var again = await host.CompleteAsync(request.OwnerEmail, code);
        var wrongToken = await host.SendCodeAsync(Wizard(token: "spatny-token-0123456789"));

        Assert.Multiple(async () =>
        {
            Assert.That(available, Is.False);
            Assert.That(send.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(await send.ErrorAsync(), Is.EqualTo(SetupService.ClosedMessage));
            Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(wrongToken.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "a closed setup does not look at the token");
            Assert.That(host.Tester.Requests, Is.Empty);
            Assert.That(await CountAsync(host), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task TheClosedSetup_StaysClosed_AfterARestart()
    {
        var first = NewHost();
        var request = Wizard();
        Assert.That((await first.CompleteAsync(request.OwnerEmail, await first.SendAndReadCodeAsync(request))).StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var restarted = NewHost(database: first.Database);

        Assert.That(await restarted.IsAvailableAsync(), Is.False);
        Assert.That((await restarted.SendCodeAsync(Wizard())).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    // ==================== two setups at once ====================

    // The second of two setups that finish together finds the organizer of the first. With the lock held by the test neither can pass: that proves the
    // setup takes the lock before it looks, so the second cannot have looked before the first created.
    [TestCase(true)]
    [TestCase(false)]
    public async Task TwoSetupsThatFinishAtOnce_CreateOneOrganization(bool holdTheLock)
    {
        var host = NewHost();
        var first = Wizard();
        var second = Wizard();
        var firstCode = await host.SendAndReadCodeAsync(first);
        var secondCode = await host.SendAndReadCodeAsync(second);

        await using var connection = new NpgsqlConnection(host.ConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        if (holdTheLock)
        {
            await using var take = new NpgsqlCommand($"SELECT pg_advisory_xact_lock(hashtext('{OrganizerRepository.SetupLockName}'))", connection, transaction);
            await take.ExecuteNonQueryAsync();
        }

        var start = new TaskCompletionSource();
        async Task<HttpStatusCode> Finish(SetupSendCodeRequest request, string code)
        {
            await start.Task;
            return (await host.CompleteAsync(request.OwnerEmail, code)).StatusCode;
        }

        var firstTask = Task.Run(() => Finish(first, firstCode));
        var secondTask = Task.Run(() => Finish(second, secondCode));
        start.SetResult();

        if (holdTheLock)
        {
            await Task.Delay(TimeSpan.FromSeconds(2));
            Assert.That(firstTask.IsCompleted || secondTask.IsCompleted, Is.False, "both wait for the lock");
            Assert.That(await CountAsync(host), Is.Zero, "nothing is created before the lock is theirs");
        }

        await transaction.CommitAsync();
        var results = (await Task.WhenAll(firstTask, secondTask)).OrderBy(s => (int)s).ToArray();

        Assert.Multiple(async () =>
        {
            Assert.That(results, Is.EqualTo(new[] { HttpStatusCode.OK, HttpStatusCode.NotFound }));
            Assert.That(await CountAsync(host), Is.EqualTo(1), "one organization");
            Assert.That(await CountAsync(host, first.OwnerEmail) + await CountAsync(host, second.OwnerEmail), Is.EqualTo(1), "one owner");
            Assert.That(await host.Factory.WithDbAsync(db => db.OrganizerMailSettings.CountAsync()), Is.EqualTo(1), "one own SMTP");
        });
    }

    // The wizard that loses the race is parked right after its check of the open setup, before anything else, while the other one finishes the whole setup
    // (it voids the codes and retires the token). The open setup, the token and the code are then checked again under the lock of the setup, so the loser is
    // told what everybody is told once the setup is done (404), not that its token (403) or its code (400) is wrong. Before the fix it was 403 here (the token
    // was already retired), or 400 when it lost between the token and the code (the flaky TwoSetupsThatFinishAtOnce_CreateOneOrganization(False)).
    [Test]
    public async Task AWizardThatPassedTheCheckOfTheOpenSetup_WhileTheOtherFinishes_IsToldTheSetupIsDone()
    {
        var gate = new CountGate();
        var host = NewHost(services: collection => collection.Replace(ServiceDescriptor.Scoped<IOrganizerRepository>(
            provider => new GatedOrganizers(ActivatorUtilities.CreateInstance<OrganizerRepository>(provider), gate))));
        var winner = Wizard();
        var loser = Wizard();
        var winnerCode = await host.SendAndReadCodeAsync(winner);
        var loserCode = await host.SendAndReadCodeAsync(loser);

        gate.Arm();
        var lost = Task.Run(() => host.CompleteAsync(loser.OwnerEmail, loserCode));
        await gate.Parked.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var won = await host.CompleteAsync(winner.OwnerEmail, winnerCode);
        gate.Released.SetResult();
        var loss = await lost.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Multiple(async () =>
        {
            Assert.That(won.StatusCode, Is.EqualTo(HttpStatusCode.OK), await won.ErrorAsync());
            Assert.That(loss.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), await loss.ErrorAsync());
            Assert.That(await loss.ErrorAsync(), Does.Contain(SetupService.ClosedMessage));
            Assert.That(await CountAsync(host), Is.EqualTo(1), "one organization");
            Assert.That(await CountAsync(host, loser.OwnerEmail), Is.Zero);
        });
    }

    // The same code sent twice at once: it works once.
    [Test]
    public async Task TheSameCodeEnteredTwiceAtOnce_CreatesOneOrganization()
    {
        var host = NewHost();
        var request = Wizard();
        var code = await host.SendAndReadCodeAsync(request);

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(async () => (await host.CompleteAsync(request.OwnerEmail, code)).StatusCode)));

        Assert.Multiple(async () =>
        {
            Assert.That(results.Count(s => s == HttpStatusCode.OK), Is.EqualTo(1));
            Assert.That(await CountAsync(host), Is.EqualTo(1));
        });
    }

    // ==================== the token of the instance ====================

    [Test]
    public async Task WithoutAConfiguredToken_AnInstanceWithoutAnOrganizer_MakesOneKeepsItAndTheSetupWorksWithIt()
    {
        var host = NewHost(new Dictionary<string, string?> { ["Setup:Token"] = null });
        host.Factory.CreateClient();

        Assert.That(File.Exists(host.TokenFile), Is.True, "the token is kept in the data folder");
        var token = (await File.ReadAllTextAsync(host.TokenFile)).Trim();
        var request = Wizard(token: token);
        var wrong = await host.SendCodeAsync(Wizard(token: TabormatApiFactory.SetupToken));
        var code = await host.SendAndReadCodeAsync(request);
        var complete = await host.CompleteAsync(request.OwnerEmail, code, token);

        Assert.Multiple(() =>
        {
            Assert.That(token.Length, Is.GreaterThanOrEqualTo(32), "at least 128 bits as text");
            Assert.That(wrong.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), "the token of the other tests is not the token of this instance");
            Assert.That(complete.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(File.Exists(host.TokenFile), Is.False, "the token goes with the setup");
        });
    }

    // The token a start made is logged once, by the line of the start (on a platform without a shell the log is the way to it), and by nothing else:
    // not by a wrong or a missing token, a refused request, a failed server, a wrong code, the end of the setup, or the next start of the instance.
    [Test]
    public async Task TheMadeToken_IsInOneLogLineOfTheStart_AndInNoOtherLogOfAWholeSetup()
    {
        var sink = new CapturingSink();
        var dataPath = Path.Combine(Path.GetTempPath(), $"tabormat-it-token-log-{Guid.NewGuid():N}");
        var host = NewHost(new Dictionary<string, string?> { ["Setup:Token"] = null, ["Instance:DataPath"] = dataPath }, sink: sink);
        try
        {
            host.Factory.CreateClient();
            var token = (await File.ReadAllTextAsync(Path.Combine(dataPath, SetupTokenStore.FileName))).Trim();
            var typed = token[..^1] + (token[^1] == 'A' ? "B" : "A"); // a near miss of the real one
            var request = Wizard(token: token);

            var attempts = new List<HttpResponseMessage>
            {
                await host.SendCodeAsync(Wizard(token: typed)),
                await host.SendCodeAsync(Wizard(token: string.Empty)),
                await host.SendCodeAsync(Wizard(token: token, host: "internal.example.test")),
                await host.SendCodeAsync(Wizard(token: token, host: FailingHost)),
                await host.CompleteAsync(request.OwnerEmail, "123456", typed),
            };
            var code = await host.SendAndReadCodeAsync(request);
            attempts.Add(await host.CompleteAsync(request.OwnerEmail, code == "000000" ? "000001" : "000000", token));
            var complete = await host.CompleteAsync(request.OwnerEmail, code, token);
            attempts.Add(complete);
            var afterTheSetup = sink.Events.Count;
            attempts.Add(await host.SendCodeAsync(Wizard(token: token)));

            var texts = sink.Texts().ToList();
            var withToken = sink.Events.Where(e => e.RenderMessage().Contains(token) || e.Properties.Values.Any(v => v.ToString().Contains(token))).ToList();
            Assert.Multiple(() =>
            {
                Assert.That(complete.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(attempts.Select(a => (int)a.StatusCode), Is.EqualTo(new[] { 403, 400, 400, 200, 403, 400, 200, 404 }));
                Assert.That(withToken, Has.Count.EqualTo(1), "one log event carries the token");
                Assert.That(withToken.Single().Level, Is.EqualTo(Serilog.Events.LogEventLevel.Warning));
                Assert.That(withToken.Single().Properties.ContainsKey("SetupToken"), Is.True, "the line of the start");
                Assert.That(texts.Count(t => t.Contains(token)), Is.EqualTo(1));
                Assert.That(texts.Any(t => t.Contains(typed)), Is.False, "a token somebody typed is not logged");
                Assert.That(sink.Events.Skip(afterTheSetup).Any(e => e.RenderMessage().Contains(token)), Is.False, "nothing after the setup");
                Assert.That(File.Exists(Path.Combine(dataPath, SetupTokenStore.FileName)), Is.False, "the file goes with the setup");
                Assert.That(texts.Any(t => t.Contains(code) || t.Contains(Password) || t.Contains(SmtpPassword)), Is.False, "nor the code nor a password");
            });
        }
        finally
        {
            if (Directory.Exists(dataPath))
            {
                Directory.Delete(dataPath, recursive: true);
            }
        }
    }

    // The token of the environment is the operator's own secret: the log says only that it is used, whoever asks with what.
    [Test]
    public async Task TheTokenOfTheEnvironment_IsNeverLogged_NotAtTheStartNorByAWholeSetup()
    {
        const string environmentToken = "token-z-prostredi-0123456789";
        var sink = new CapturingSink();
        var host = NewHost(new Dictionary<string, string?> { ["Setup:Token"] = environmentToken }, sink: sink);
        var request = Wizard(token: environmentToken);

        await host.SendCodeAsync(Wizard(token: "token-z-prostredi-0123456780"));
        var code = await host.SendAndReadCodeAsync(request);
        var complete = await host.CompleteAsync(request.OwnerEmail, code, environmentToken);

        var texts = sink.Texts().ToList();
        Assert.Multiple(() =>
        {
            Assert.That(complete.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(texts.Any(t => t.Contains(environmentToken)), Is.False);
            Assert.That(texts.Any(t => t.Contains("token-z-prostredi-0123456780")), Is.False, "nor a near miss that was typed");
            Assert.That(texts.Any(t => t.Contains("uses the token of the environment") && t.Contains("Setup__Token")), Is.True, "it says that it is used");
        });
    }

    [Test]
    [UnsupportedOSPlatform("windows")]
    public void TheMadeToken_IsReadableByItsOwnerOnly()
    {
        Assume.That(OperatingSystem.IsWindows(), Is.False);
        var host = NewHost(new Dictionary<string, string?> { ["Setup:Token"] = null });
        host.Factory.CreateClient();

        Assert.That(File.GetUnixFileMode(host.TokenFile), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
    }

    // The operator who restarts the API before he opens the page finds the same token.
    [Test]
    public async Task AtTheNextStartOfAnOpenSetup_TheTokenIsTheSame()
    {
        var first = NewHost(new Dictionary<string, string?> { ["Setup:Token"] = null });
        first.Factory.CreateClient();
        var token = (await File.ReadAllTextAsync(first.TokenFile)).Trim();

        var second = NewHost(new Dictionary<string, string?> { ["Setup:Token"] = null, ["Instance:DataPath"] = first.Factory.DataPath }, first.Database);
        var request = Wizard(token: token);

        Assert.That((await second.SendCodeAsync(request)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await File.ReadAllTextAsync(first.TokenFile)).Trim(), Is.EqualTo(token));
    }

    [Test]
    public async Task TheTokenOfTheEnvironment_IsUsed_AndNoFileIsMade()
    {
        var host = NewHost(new Dictionary<string, string?> { ["Setup:Token"] = "token-z-prostredi-0123456789" });

        var response = await host.SendCodeAsync(Wizard(token: "token-z-prostredi-0123456789"));

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(Directory.Exists(host.Factory.DataPath), Is.False, "the folder is not touched");
        });
    }

    [Test]
    public void ATokenOfTheEnvironmentThatIsTooShort_StopsTheStart()
    {
        var sink = new CapturingSink();
        var host = NewHost(new Dictionary<string, string?> { ["Setup:Token"] = "kratky" }, sink: sink);

        var failure = Assert.Catch(() => host.Factory.CreateClient());

        Assert.Multiple(() =>
        {
            Assert.That(failure!.ToString(), Does.Contain("Setup__Token").And.Not.Contain("kratky"), "the error names the setting, not its value");
            Assert.That(sink.Texts().Any(t => t.Contains("kratky")), Is.False, "nor does the log");
        });
    }

    // An instance that has its organization makes no token (and does not log one), and the file of a token that was left over is deleted.
    [Test]
    public async Task AnInstanceThatIsSetUp_MakesNoToken_AndDeletesTheFileThatWasLeftOver()
    {
        var first = NewHost(new Dictionary<string, string?> { ["Instance:AllowMultipleOrganizers"] = "true" });
        await first.Factory.RegisterOrganizerAsync();
        var dataPath = Path.Combine(Path.GetTempPath(), $"tabormat-it-leftover-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dataPath);
        var leftover = Path.Combine(dataPath, SetupTokenStore.FileName);
        await File.WriteAllTextAsync(leftover, "zbyly-token-0123456789abcdef");
        try
        {
            var sink = new CapturingSink();
            var closed = NewHost(new Dictionary<string, string?> { ["Setup:Token"] = null, ["Instance:DataPath"] = dataPath }, first.Database, sink);

            Assert.That(await closed.IsAvailableAsync(), Is.False);
            Assert.That(File.Exists(leftover), Is.False);
            Assert.That((await closed.SendCodeAsync(Wizard(token: "zbyly-token-0123456789abcdef"))).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(Directory.GetFiles(dataPath), Is.Empty);
            Assert.That(sink.Texts().Any(t => t.Contains("zbyly-token-0123456789abcdef")), Is.False, "the token that was left over is not logged, nor is the one that was typed");
        }
        finally
        {
            Directory.Delete(dataPath, recursive: true);
        }
    }

    // The test switch keeps the setup open on an instance that has an organizer (the e2e flow runs on a shared stack), and the token stays valid.
    [Test]
    public async Task WithTheTestSwitch_TheSetupStaysOpen_AndCanBeRunAgain()
    {
        var host = NewHost(new Dictionary<string, string?> { ["Instance:AllowMultipleOrganizers"] = "true" });
        await host.Factory.RegisterOrganizerAsync();

        Assert.That(await host.IsAvailableAsync(), Is.True);
        foreach (var _ in Enumerable.Range(0, 2))
        {
            var request = Wizard();
            var code = await host.SendAndReadCodeAsync(request);
            var response = await host.CompleteAsync(request.OwnerEmail, code);
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.ErrorAsync());
        }

        Assert.That(await CountAsync(host), Is.EqualTo(3), "the one of the registration and two of the setups");
        Assert.That(await host.IsAvailableAsync(), Is.True);
    }
}
