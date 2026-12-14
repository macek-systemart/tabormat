using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.MailSending;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// The sending and reply settings of an organizer (D-097) through the real API on PostgreSQL: what is stored and what is never returned, who may
/// write, the test of the server (a stub stands in for the connection), the budget of the test, and the e-mails the settings change, end to end
/// through the real status change and the recording queue.
/// </summary>
public class OrganizerMailSettingsTests
{
    private const string Password = "Heslo-pořadatele-1!";
    private const string FailingHost = "fail.orlici.example";

    // The SMTP server of the instance: the e-mails of an organizer without a server of their own go through it (it is never connected in the tests).
    private static readonly Dictionary<string, string?> InstanceSmtp = new()
    {
        ["Smtp:Host"] = "smtp.instance.example",
        ["Smtp:Port"] = "1025",
        ["Smtp:UseSsl"] = "false",
        ["Smtp:FromEmail"] = "noreply@instance.example"
    };

    private TabormatApiFactory _factory = null!;
    private TabormatApiFactory _bare = null!;
    private TabormatApiFactory _noKey = null!;
    private TabormatApiFactory _limited = null!;
    private StubTester _tester = null!;
    private SecretProtector _secrets = null!;

    [OneTimeSetUp]
    public void SetUp()
    {
        _tester = new StubTester();
        _secrets = new SecretProtector(Options.Create(new MailSecretsSettings { Key = TabormatApiFactory.MailSecretsKey }));
        _factory = new TabormatApiFactory(new Dictionary<string, string?>(InstanceSmtp), Stubs);
        _bare = new TabormatApiFactory(configureServices: Stubs);
        _noKey = new TabormatApiFactory(new Dictionary<string, string?>(InstanceSmtp) { ["MailSecrets:Key"] = "" }, Stubs);
        _limited = new TabormatApiFactory(new Dictionary<string, string?> { ["RateLimiting:SmtpTestPermitLimit"] = "2" }, Stubs);
    }

    [OneTimeTearDown]
    public void TearDown()
    {
        _factory.Dispose();
        _bare.Dispose();
        _noKey.Dispose();
        _limited.Dispose();
    }

    private void Stubs(IServiceCollection services)
    {
        services.Replace(ServiceDescriptor.Singleton<IOwnSmtpTester>(_tester));
        services.Replace(ServiceDescriptor.Singleton<IMailHostResolver>(new PublicResolver()));
    }

    /// <summary>The test of the connection without a connection: a host that fails, and the requests it was asked for.</summary>
    private sealed class StubTester : IOwnSmtpTester
    {
        public ConcurrentQueue<OwnSmtpTestRequest> Requests { get; } = new();

        public Task<OwnSmtpTestResult> TestAsync(OwnSmtpTestRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Enqueue(request);
            return Task.FromResult(request.Host == FailingHost ? OwnSmtpTestResult.Failed(EmailEventCategories.AuthenticationFailed) : OwnSmtpTestResult.Passed);
        }
    }

    /// <summary>Every name resolves to a public address, except one that names the platform's own network.</summary>
    private sealed class PublicResolver : IMailHostResolver
    {
        public Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<IPAddress>>([host.StartsWith("internal.", StringComparison.Ordinal) ? IPAddress.Parse("10.0.0.5") : IPAddress.Parse("93.184.216.34")]);
    }

    private static UpdateMailSettingsRequest OwnSmtp(
        string host = "smtp.orlici.example", string? password = Password, MailReplyMode replyMode = MailReplyMode.ContactEmail,
        int port = 587, string from = "tabor@orlici.example") => new()
    {
        Host = host,
        Port = port,
        Security = OwnSmtpSecurity.StartTls,
        Username = "tabor@orlici.example",
        Password = password,
        OwnFromEmail = from,
        OwnFromName = "Tábor Slunce",
        ReplyMode = replyMode
    };

    private static string Url(ApiSession organizer, string suffix = "") => $"/api/organizers/{organizer.OrganizerId}/mail-settings{suffix}";

    private static Task<HttpResponseMessage> PutAsync(ApiSession organizer, UpdateMailSettingsRequest request) =>
        organizer.Client.PutAsJsonAsync(Url(organizer), request);

    private static Task<HttpResponseMessage> TestAsync(ApiSession organizer) => organizer.Client.PostAsync(Url(organizer, "/smtp-test"), null);

    private static async Task<MailSettingsResponse> BodyAsync(HttpResponseMessage response)
    {
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<MailSettingsResponse>())!;
    }

    private static async Task<MailSettingsResponse> SaveAsync(ApiSession organizer, UpdateMailSettingsRequest request) => await BodyAsync(await PutAsync(organizer, request));

    private static async Task<SmtpTestResponse> RunTestAsync(ApiSession organizer)
    {
        var response = await TestAsync(organizer);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<SmtpTestResponse>())!;
    }

    private Task<OrganizerMailSettings> StoredAsync(ApiSession organizer, TabormatApiFactory? factory = null) =>
        (factory ?? _factory).WithDbAsync(db => db.OrganizerMailSettings.AsNoTracking().SingleAsync(s => s.OrganizerId == organizer.OrganizerId));

    // ==================== the settings ====================

    [Test]
    public async Task AnOrganizerThatNeverSavedAnything_GetsTheDefaults()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var settings = await BodyAsync(await organizer.Client.GetAsync(Url(organizer)));

        Assert.Multiple(() =>
        {
            Assert.That(settings.Host, Is.Null, "no own server: the e-mails go through the one of the instance");
            Assert.That(settings.ReplyMode, Is.EqualTo(MailReplyMode.ContactEmail));
            Assert.That(settings.OwnSmtpAvailable, Is.True);
            Assert.That(settings.OwnSmtpActive, Is.False);
            Assert.That(settings.OwnMailboxAddress, Is.EqualTo(organizer.Email));
        });
        Assert.That(await _factory.WithDbAsync(db => db.OrganizerMailSettings.AnyAsync(s => s.OrganizerId == organizer.OrganizerId)), Is.False, "a read creates nothing");
    }

    [Test]
    public async Task OwnSmtp_StoresThePasswordEncrypted_AndNeverReturnsItInAnyAnswer()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var put = await PutAsync(organizer, OwnSmtp());
        var putBody = await put.Content.ReadAsStringAsync();
        var getBody = await (await organizer.Client.GetAsync(Url(organizer))).Content.ReadAsStringAsync();
        var testBody = await (await TestAsync(organizer)).Content.ReadAsStringAsync();

        Assert.That(put.StatusCode, Is.EqualTo(HttpStatusCode.OK), putBody);
        foreach (var body in new[] { putBody, getBody, testBody })
        {
            Assert.That(body, Does.Not.Contain(Password).And.Not.Contain("v1.").And.Not.Contain("PasswordCipher"));
        }

        Assert.That(JsonDocument.Parse(getBody).RootElement.GetProperty("hasPassword").GetBoolean(), Is.True);
        var stored = await StoredAsync(organizer);
        Assert.That(stored.PasswordCipher, Does.StartWith("v1.").And.Not.Contain(Password));
        Assert.That(_secrets.Decrypt(stored.PasswordCipher!), Is.EqualTo(Password));
    }

    [Test]
    public async Task TheAdminReadsTheSettings_ButCannotWriteOrTest()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await SaveAsync(organizer, OwnSmtp());
        var admin = await _factory.LoginAdminAsync();

        var read = await admin.Client.GetAsync(Url(organizer));
        var write = await admin.Client.PutAsJsonAsync(Url(organizer), OwnSmtp(host: "smtp.evil.example"));
        var test = await admin.Client.PostAsync(Url(organizer, "/smtp-test"), null);

        Assert.Multiple(() =>
        {
            Assert.That(read.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(write.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(test.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });
        Assert.That(await write.ErrorAsync(), Is.EqualTo(ResourceAccess.AdminCannotAct));
        Assert.That((await StoredAsync(organizer)).Host, Is.EqualTo("smtp.orlici.example"));
    }

    [Test]
    public async Task AnotherOrganizer_CannotReadWriteOrTest_ThePasswordHoldersSettings()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var stranger = await _factory.RegisterOrganizerAsync();
        await SaveAsync(organizer, OwnSmtp());

        var read = await stranger.Client.GetAsync(Url(organizer));
        var write = await stranger.Client.PutAsJsonAsync(Url(organizer), OwnSmtp(host: "smtp.evil.example"));
        var test = await stranger.Client.PostAsync(Url(organizer, "/smtp-test"), null);

        Assert.Multiple(() =>
        {
            Assert.That(read.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(write.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(test.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });
        Assert.That(_tester.Requests.Any(r => r.Host == "smtp.evil.example"), Is.False);
    }

    [Test]
    public async Task APasswordIsRequiredAgain_WhenTheServerChanges_SoTheStoredOneNeverGoesToAnotherServer()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await SaveAsync(organizer, OwnSmtp());
        await RunTestAsync(organizer);
        var cipher = (await StoredAsync(organizer)).PasswordCipher;

        var withoutPassword = await PutAsync(organizer, OwnSmtp(host: "smtp.evil.example", password: null));

        Assert.That(withoutPassword.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await withoutPassword.ErrorAsync(), Is.EqualTo(OrganizerMailSettingsService.PasswordAgainError));
        var stored = await StoredAsync(organizer);
        Assert.That(stored.Host, Is.EqualTo("smtp.orlici.example"));
        Assert.That(stored.PasswordCipher, Is.EqualTo(cipher));
        Assert.That(stored.VerifiedAt, Is.Not.Null, "a refused change leaves everything as it was");
    }

    [Test]
    public async Task AChangedServer_LosesTheVerification_UntilTheNextPassedTest()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await SaveAsync(organizer, OwnSmtp());
        var verified = await RunTestAsync(organizer);

        var changed = await SaveAsync(organizer, OwnSmtp(host: "smtp2.orlici.example"));
        var retested = await RunTestAsync(organizer);
        var after = await BodyAsync(await organizer.Client.GetAsync(Url(organizer)));

        Assert.Multiple(() =>
        {
            Assert.That(verified.Success, Is.True);
            Assert.That(changed.VerifiedAt, Is.Null);
            Assert.That(changed.OwnSmtpActive, Is.False);
            Assert.That(retested.Success, Is.True);
            Assert.That(after.VerifiedAt, Is.Not.Null);
            Assert.That(after.OwnSmtpActive, Is.True);
        });
    }

    [Test]
    public async Task TheTest_SendsTheTestMessageToTheContactEmail_WithTheStoredPassword_AndAFailureIsACategory()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await SaveAsync(organizer, OwnSmtp(host: FailingHost));

        var result = await RunTestAsync(organizer);
        var settings = await BodyAsync(await organizer.Client.GetAsync(Url(organizer)));

        var request = _tester.Requests.Last(r => r.Host == FailingHost);
        Assert.Multiple(() =>
        {
            Assert.That(request.Recipient, Is.EqualTo(organizer.Email), "the contact e-mail of the organizer");
            Assert.That(request.Password, Is.EqualTo(Password));
            Assert.That(request.FromEmail, Is.EqualTo("tabor@orlici.example"));
            Assert.That(result.Success, Is.False);
            Assert.That(result.Category, Is.EqualTo(EmailEventCategories.AuthenticationFailed));
            Assert.That(settings.VerifiedAt, Is.Null);
            Assert.That(settings.LastFailureCategory, Is.EqualTo(EmailEventCategories.AuthenticationFailed));
        });
    }

    [Test]
    public async Task TheTestWithoutASavedServer_Is409()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var response = await TestAsync(organizer);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(await response.ErrorAsync(), Is.EqualTo(OrganizerMailSettingsService.NothingToTestError));
    }

    [Test]
    public async Task AHostThatNamesThePlatformsNetwork_IsRefusedAtSaving_WithoutTheAddressInTheAnswer()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var response = await PutAsync(organizer, OwnSmtp(host: "internal.orlici.example"));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        var error = await response.ErrorAsync();
        Assert.That(error, Is.EqualTo(MailHostRejectionTexts.For(MailHostRejection.AddressNotAllowed)));
        Assert.That(error, Does.Not.Contain("10.0.0.5"));
        Assert.That(await _factory.WithDbAsync(db => db.OrganizerMailSettings.AnyAsync(s => s.OrganizerId == organizer.OrganizerId)), Is.False);
    }

    [TestCase(25)]
    [TestCase(5432)]
    [TestCase(5672)]
    public async Task APortThatIsNotAMailPort_IsRefusedAtSaving_ExceptWhereTheMailPortsAre(int port)
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var response = await PutAsync(organizer, OwnSmtp(port: port));

        Assert.That(response.StatusCode, Is.EqualTo(port == 25 ? HttpStatusCode.OK : HttpStatusCode.BadRequest));
    }

    [TestCase("""{"host":"smtp.orlici.example","port":70000,"ownFromEmail":"tabor@orlici.example"}""")]
    [TestCase("""{"host":"smtp.orlici.example","port":587,"ownFromEmail":"nope"}""")]
    [TestCase("""{"replyMode":"Carrier","host":"smtp.orlici.example","port":587,"ownFromEmail":"tabor@orlici.example"}""")]
    public async Task InvalidSettings_AreRefusedWith400_AndNothingIsStored(string json)
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var response = await organizer.Client.PutAsync(Url(organizer), new StringContent(json, System.Text.Encoding.UTF8, "application/json"));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await _factory.WithDbAsync(db => db.OrganizerMailSettings.AnyAsync(s => s.OrganizerId == organizer.OrganizerId)), Is.False);
    }

    // ==================== without the key ====================

    [Test]
    public async Task WithoutTheKey_OwnSmtpIsUnavailable_WithAnExplanation_ButTheRepliesStillSave()
    {
        var organizer = await _noKey.RegisterOrganizerAsync();

        var settings = await BodyAsync(await organizer.Client.GetAsync(Url(organizer)));
        var own = await PutAsync(organizer, OwnSmtp());
        var test = await TestAsync(organizer);
        var replies = await SaveAsync(organizer, new UpdateMailSettingsRequest { ReplyMode = MailReplyMode.OwnMailbox });

        Assert.Multiple(() =>
        {
            Assert.That(settings.OwnSmtpAvailable, Is.False);
            Assert.That(own.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(test.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(replies.ReplyMode, Is.EqualTo(MailReplyMode.OwnMailbox));
        });
        Assert.That(await own.ErrorAsync(), Is.EqualTo(OrganizerMailSettingsService.UnavailableError));
    }

    // ==================== the budget of the test ====================

    [Test]
    public async Task TheTest_IsLimitedPerUser_AndTheBudgetOfOneOrganizerDoesNotTouchAnother()
    {
        var first = await _limited.RegisterOrganizerAsync();
        var second = await _limited.RegisterOrganizerAsync();
        await SaveAsync(first, OwnSmtp());
        await SaveAsync(second, OwnSmtp());

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++)
        {
            statuses.Add((await TestAsync(first)).StatusCode);
        }

        Assert.That(statuses, Is.EqualTo(new[] { HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests }));
        Assert.That((await TestAsync(second)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await first.Client.GetAsync(Url(first))).StatusCode, Is.EqualTo(HttpStatusCode.OK), "only the test is limited");
    }

    // ==================== no mail set up ====================

    private static EmailOutboxMessage Outbox(Guid? organizerId, bool awaitsMailSetup, DateTime? deadAt = null) => new()
    {
        Id = Guid.NewGuid(),
        MessageId = Guid.NewGuid(),
        Payload = "{}",
        OrganizerId = organizerId,
        AwaitsMailSetup = awaitsMailSetup,
        DeadAt = deadAt,
        NextAttemptAt = DateTime.UtcNow,
        CreatedAt = DateTime.UtcNow
    };

    [Test]
    public async Task WithoutAnyServer_TheSettingsSayTheMailIsNotSet_AndCountTheEmailsOfTheOrganizerThatWait()
    {
        var organizer = await _bare.RegisterOrganizerAsync();
        var other = await _bare.RegisterOrganizerAsync();
        await _bare.WithDbAsync(async db =>
        {
            db.EmailOutboxMessages.AddRange(
                Outbox(organizer.OrganizerId, awaitsMailSetup: true),
                Outbox(organizer.OrganizerId, awaitsMailSetup: true),
                Outbox(organizer.OrganizerId, awaitsMailSetup: true, deadAt: DateTime.UtcNow),
                Outbox(organizer.OrganizerId, awaitsMailSetup: false),
                Outbox(other.OrganizerId, awaitsMailSetup: true),
                Outbox(null, awaitsMailSetup: true));
            await db.SaveChangesAsync();
        });

        var settings = await BodyAsync(await organizer.Client.GetAsync(Url(organizer)));

        Assert.Multiple(() =>
        {
            Assert.That(settings.MailNotConfigured, Is.True);
            Assert.That(settings.WaitingEmailCount, Is.EqualTo(2), "only the live waiting e-mails of this organizer");
        });
    }

    [Test]
    public async Task WithTheInstanceSmtp_TheMailIsSet_AndNothingIsCounted()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var settings = await BodyAsync(await organizer.Client.GetAsync(Url(organizer)));

        Assert.Multiple(() =>
        {
            Assert.That(settings.MailNotConfigured, Is.False);
            Assert.That(settings.WaitingEmailCount, Is.EqualTo(0));
        });
    }

    [Test]
    public async Task WithoutTheInstanceSmtp_AVerifiedOwnServerSetsTheMail()
    {
        var organizer = await _bare.RegisterOrganizerAsync();
        await SaveAsync(organizer, OwnSmtp());
        await RunTestAsync(organizer);

        var settings = await BodyAsync(await organizer.Client.GetAsync(Url(organizer)));

        Assert.Multiple(() =>
        {
            Assert.That(settings.OwnSmtpActive, Is.True);
            Assert.That(settings.MailNotConfigured, Is.False);
            Assert.That(settings.WaitingEmailCount, Is.EqualTo(0));
        });
    }

    // ==================== the e-mails ====================

    private sealed record Sent(ApiSession Parent, EmailMessage Confirmed, EmailMessage Approved);

    /// <summary>The parent applies and the organizer approves: two e-mails of the application to the parent, built from the organizer's settings at that moment.</summary>
    private static async Task<Sent> ApproveAnApplicationAsync(TabormatApiFactory factory, ApiSession organizer)
    {
        await organizer.SetLegalTextsAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        var approve = await organizer.SetStatusResponseAsync(applicationId, ApplicationStatus.Approved);
        Assert.That(approve.StatusCode, Is.EqualTo(HttpStatusCode.OK), await approve.Content.ReadAsStringAsync());

        var emails = factory.EmailQueue.EmailsTo(parent.Email).ToList();
        return new Sent(parent, emails.Single(e => e.TemplateCode == "application_confirmed"), emails.Single(e => e.TemplateCode == "application_approved"));
    }

    private static IEnumerable<EmailMessage> Both(Sent sent) => [sent.Confirmed, sent.Approved];

    /// <summary>The route the dispatcher chooses for the e-mail now: the server is not decided when the e-mail is queued (null = none, the e-mail waits for the mail to be set up).</summary>
    private static async Task<MailRoute?> RouteOfAsync(TabormatApiFactory factory, EmailMessage email)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IMailRouteResolver>().ResolveAsync(email.OrganizerId, CancellationToken.None);
    }

    private static async Task<List<EmailRoute?>> RoutesAsync(TabormatApiFactory factory, Sent sent)
    {
        var routes = new List<EmailRoute?>();
        foreach (var email in Both(sent))
        {
            routes.Add((await RouteOfAsync(factory, email))?.Kind);
        }

        return routes;
    }

    [Test]
    public async Task Sending_NoOwnSmtp_TheEmailNamesTheOrganizer_GoesThroughTheInstanceSmtp_AndRepliesGoWhereTheyAlwaysWent()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var sent = await ApproveAnApplicationAsync(_factory, organizer);

        foreach (var email in Both(sent))
        {
            Assert.That(email.OrganizerId, Is.EqualTo(organizer.OrganizerId), email.TemplateCode);
            Assert.That(email.Transport, Is.Null, "the server is chosen when the e-mail is sent, never when it is queued");
            Assert.That(email.ReplyTo, Is.EqualTo(organizer.Email), email.TemplateCode);
        }

        Assert.That(await RoutesAsync(_factory, sent), Has.All.EqualTo(EmailRoute.Instance));
    }

    [Test]
    public async Task Sending_NoOwnSmtpAndNoInstanceSmtp_TheEmailHasNoRoute_SoItWaitsForTheMailToBeSetUp()
    {
        var organizer = await _bare.RegisterOrganizerAsync();

        var sent = await ApproveAnApplicationAsync(_bare, organizer);

        foreach (var email in Both(sent))
        {
            Assert.That(await RouteOfAsync(_bare, email), Is.Null, email.TemplateCode);
        }
    }

    [Test]
    public async Task Sending_OwnSmtpSavedButNeverTested_IsNotUsed()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await SaveAsync(organizer, OwnSmtp());

        var sent = await ApproveAnApplicationAsync(_factory, organizer);

        Assert.That(await RoutesAsync(_factory, sent), Has.All.EqualTo(EmailRoute.Instance));
    }

    [Test]
    public async Task Sending_OwnSmtpVerified_TheRouteCarriesTheTransportWithTheCipher_AndTheQueuedMessageNeverHoldsAPassword()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await SaveAsync(organizer, OwnSmtp());
        await RunTestAsync(organizer);
        var cipher = (await StoredAsync(organizer)).PasswordCipher!;

        var sent = await ApproveAnApplicationAsync(_factory, organizer);

        foreach (var email in Both(sent))
        {
            var route = await RouteOfAsync(_factory, email);
            Assert.That(route, Is.Not.Null, email.TemplateCode);
            Assert.That(route!.Value.Kind, Is.EqualTo(EmailRoute.OwnSmtp), email.TemplateCode);
            var transport = route.Value.Transport!;
            Assert.Multiple(() =>
            {
                Assert.That(transport.Host, Is.EqualTo("smtp.orlici.example"));
                Assert.That(transport.Port, Is.EqualTo(587));
                Assert.That(transport.Security, Is.EqualTo(EmailTransportSecurity.StartTls));
                Assert.That(transport.Username, Is.EqualTo("tabor@orlici.example"));
                Assert.That(transport.FromEmail, Is.EqualTo("tabor@orlici.example"));
                Assert.That(transport.FromName, Is.EqualTo("Tábor Slunce"));
                Assert.That(_secrets.Decrypt(transport.PasswordCipher), Is.EqualTo(Password));
                Assert.That(email.OrganizerId, Is.EqualTo(organizer.OrganizerId));
                Assert.That(email.Transport, Is.Null, "the queued message holds no server, so no password and no cipher");
                var json = JsonSerializer.Serialize(email);
                Assert.That(json, Does.Not.Contain(Password).And.Not.Contain(cipher));
            });
        }
    }

    [Test]
    public async Task Sending_RepliesToTheOwnMailbox_GoToTheOwnAddress()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await SaveAsync(organizer, OwnSmtp(replyMode: MailReplyMode.OwnMailbox));
        await RunTestAsync(organizer);

        var sent = await ApproveAnApplicationAsync(_factory, organizer);

        Assert.That(Both(sent).Select(e => e.ReplyTo), Has.All.EqualTo("tabor@orlici.example"));
    }

    [Test]
    public async Task Sending_RepliesToTheOwnMailbox_WithoutAnOwnServer_GoToTheContactEmail()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await SaveAsync(organizer, new UpdateMailSettingsRequest { ReplyMode = MailReplyMode.OwnMailbox });

        var sent = await ApproveAnApplicationAsync(_factory, organizer);

        Assert.That(Both(sent).Select(e => e.ReplyTo), Has.All.EqualTo(organizer.Email));
        Assert.That(await RoutesAsync(_factory, sent), Has.All.EqualTo(EmailRoute.Instance));
    }

    [Test]
    public async Task Sending_AfterTheServerChanged_NoOwnRouteUntilItIsTestedAgain()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await SaveAsync(organizer, OwnSmtp());
        await RunTestAsync(organizer);
        await SaveAsync(organizer, OwnSmtp(host: "smtp2.orlici.example"));

        var sent = await ApproveAnApplicationAsync(_factory, organizer);

        Assert.That(await RoutesAsync(_factory, sent), Has.All.EqualTo(EmailRoute.Instance));
    }

    [Test]
    public async Task Sending_AFailedTest_NeverUsesTheServer()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await SaveAsync(organizer, OwnSmtp(host: FailingHost));
        await RunTestAsync(organizer);

        var sent = await ApproveAnApplicationAsync(_factory, organizer);

        Assert.That(await RoutesAsync(_factory, sent), Has.All.EqualTo(EmailRoute.Instance));
    }

    [Test]
    public async Task Sending_VerifiedButTheKeyIsGone_TheOwnServerIsNotUsable_SoTheRouteIsTheOneOfTheInstance()
    {
        var organizer = await _noKey.RegisterOrganizerAsync();
        await _noKey.WithDbAsync(async db =>
        {
            db.OrganizerMailSettings.Add(new OrganizerMailSettings
            {
                Id = Guid.NewGuid(), OrganizerId = organizer.OrganizerId!.Value, Host = "smtp.orlici.example",
                Port = 587, Username = "tabor@orlici.example", PasswordCipher = "v1.k.n.c.t", OwnFromEmail = "tabor@orlici.example",
                VerifiedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        });

        var sent = await ApproveAnApplicationAsync(_noKey, organizer);

        // The password cannot be read without the key, so the own server is not in use at all and the route is the one of the instance. (A server that is in
        // use and fails has no backup: that is the retry through the same server, covered by the dispatcher tests.)
        Assert.That(await RoutesAsync(_noKey, sent), Has.All.EqualTo(EmailRoute.Instance));
    }

    [Test]
    public async Task Sending_TheSettingsOfOneOrganizer_NeverApplyToAnother()
    {
        var own = await _factory.RegisterOrganizerAsync();
        await SaveAsync(own, OwnSmtp());
        await RunTestAsync(own);
        var plain = await _factory.RegisterOrganizerAsync();

        var sent = await ApproveAnApplicationAsync(_factory, plain);

        Assert.That(await RoutesAsync(_factory, sent), Has.All.EqualTo(EmailRoute.Instance));
    }
}
