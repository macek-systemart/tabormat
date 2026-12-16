using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tabormat.Api.Demo;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Infrastructure.Demo;
using Tabormat.Infrastructure.Services;
using Tabormat.Shared;
using Tabormat.Shared.Branding;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// „Vlastní pořadatel“ of the demo: two visitors make a trial organization each on a demo with its sample data (the real pipeline, the real outbox), and
// neither sees anything of the other or of the sample organization, nor they of him: events, applications, invoices, files, mail, brand. The limits, the
// failure half way, the 404 outside a demo, the reset and the next start have hosts of their own.
public class DemoOrganizersTests
{
    private const string Path = "/api/demo/organizers";

    private static readonly string SampleOrganizer = $"poradatel@{DemoAccounts.Domain}";

    private IsolatedDatabase _database = null!;
    private TabormatApiFactory _demo = null!;
    private CreateDemoOrganizerResponse _a = null!;
    private CreateDemoOrganizerResponse _b = null!;
    private ApiSession _organizerA = null!;
    private ApiSession _organizerB = null!;
    private ApiSession _sample = null!;
    private int _sampleMailBefore;
    private int _sampleParentMailBefore;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _database = new IsolatedDatabase("demo_organizers");
        _demo = Host(_database);
        _sample = await _demo.LoginAsync(SampleOrganizer, DemoAccounts.Password);
        await DispatchAsync();
        _sampleMailBefore = await MailCountAsync(_sample);
        _sampleParentMailBefore = await MailCountAsync(await _demo.LoginAsync($"rodic1@{DemoAccounts.Domain}", DemoAccounts.Password));

        _a = await CreateAsync(_demo, new CreateDemoOrganizerRequest { OrganizationName = "  Skauti od Řeky, z.s. ", ShortName = " Skauti ", BrandColor = "#1a7f4b" });
        _b = await CreateAsync(_demo, new CreateDemoOrganizerRequest { OrganizationName = "Turisté na zkoušku" });
        _organizerA = SessionOf(_demo, _a.Session);
        _organizerB = SessionOf(_demo, _b.Session);
        await DispatchAsync();
    }

    [OneTimeTearDown]
    public async Task TearDown()
    {
        _demo.Dispose();
        await _database.DisposeAsync();
    }

    /// <summary>A demo with the real outbox (the hosts of the tests record the queue instead) and limits out of the way of the tests.</summary>
    private static TabormatApiFactory Host(IsolatedDatabase database, Dictionary<string, string?>? more = null, Action<IServiceCollection>? configureServices = null)
    {
        var config = new Dictionary<string, string?> { ["Demo:TrialOrganizersPerHour"] = "1000" };
        foreach (var (key, value) in more ?? [])
        {
            config[key] = value;
        }

        return DemoSeederTests.DemoHost(database, overrides: config, configureServices: services =>
        {
            services.RemoveAll<IEmailQueueService>();
            services.AddScoped<IEmailQueueService, OutboxEmailQueueService>();
            configureServices?.Invoke(services);
        });
    }

    private async Task DispatchAsync()
    {
        while (true)
        {
            using var scope = _demo.Services.CreateScope();
            if (await scope.ServiceProvider.GetRequiredService<IEmailOutboxDispatcher>().DispatchPendingAsync(CancellationToken.None) == 0)
            {
                return;
            }
        }
    }

    private static async Task<CreateDemoOrganizerResponse> CreateAsync(TabormatApiFactory factory, CreateDemoOrganizerRequest request)
    {
        var response = await factory.CreateClient().PostAsJsonAsync(Path, request);
        await CampFlow.EnsureAsync(response, HttpStatusCode.Created, "trial organization");
        Assert.That(response.Headers.CacheControl?.NoStore, Is.True, "the answer carries a password");
        return (await response.Content.ReadFromJsonAsync<CreateDemoOrganizerResponse>())!;
    }

    private static ApiSession SessionOf(TabormatApiFactory factory, LoginResponse login)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.Token);
        return new ApiSession(client, login.Email, login.UserId, login.Role.ToString(), login.OrganizerId);
    }

    private static async Task<int> MailCountAsync(ApiSession session) =>
        (await session.Client.GetFromJsonAsync<PaginatedResponse<DemoEmailListItemResponse>>("/api/demo/emails?page=1&pageSize=50"))!.TotalCount;

    private static Task<InstanceInfoResponse> InstanceAsync(HttpClient client) =>
        client.GetFromJsonAsync<InstanceInfoResponse>("/api/system/instance")!;

    // ---------- what the visitor gets ----------

    [Test]
    public async Task TheVisitor_IsSignedIn_AndComesBackWithTheSignInHeWasGiven()
    {
        var back = await _demo.LoginAsync(_a.Session.Email, _a.Password);
        var parent = await _demo.LoginAsync(_a.ParentEmail, _a.Password);
        var applications = await parent.Client.GetFromJsonAsync<PaginatedResponse<ParentApplicationListItemResponse>>("/api/parents/me/applications?page=1&pageSize=50");

        Assert.Multiple(() =>
        {
            Assert.That(_a.Session.Role, Is.EqualTo(UserRole.Organizer));
            Assert.That(_a.Session.FullName, Is.EqualTo("Skauti od Řeky, z.s."));
            Assert.That(_a.Session.Email, Does.Match($"^zkouska-[a-z0-9]{{8}}@{DemoAccounts.Domain}$"));
            Assert.That(_a.Password, Has.Length.EqualTo(14).And.Not.EqualTo(_b.Password));
            Assert.That(back.OrganizerId, Is.EqualTo(_a.Session.OrganizerId));
            Assert.That(applications!.Items.Select(i => i.CampId), Is.EqualTo(new[] { _a.CampId }), "the parent of the trial organization has his application there");
        });
    }

    [Test]
    public async Task TheOrganization_HasAnOpenEvent_WithApplicationsInDifferentStates_InvoicesAndDocuments()
    {
        var organizerId = _a.Session.OrganizerId!.Value;
        var (camps, states, invoices, documents, changes) = await _demo.WithDbAsync(async db => (
            await db.Camps.Where(c => c.OrganizerId == organizerId).Select(c => new { c.Id, c.IsRegistrationOpen }).ToListAsync(),
            await db.Applications.Where(a => a.Camp.OrganizerId == organizerId).Select(a => a.Status).ToListAsync(),
            await db.Invoices.Where(i => i.OrganizerId == organizerId).Select(i => i.Status).ToListAsync(),
            await db.ApplicationDocuments.Where(d => d.Application.Camp.OrganizerId == organizerId).Select(d => d.Status).ToListAsync(),
            await db.ApplicationChangeRequests.CountAsync(r => r.Application.Camp.OrganizerId == organizerId && r.Status == ChangeRequestStatus.Pending)));
        var guardianAddresses = await _demo.WithDbAsync(db => db.PrimaryGuardians.Where(g => g.Application.Camp.OrganizerId == organizerId).Select(g => g.Email)
            .Concat(db.SecondaryGuardians.Where(g => g.Application.Camp.OrganizerId == organizerId && g.Email != null).Select(g => g.Email!)).ToListAsync());
        var policy = await _demo.CreateClient().GetFromJsonAsync<CampPrivacyInfoResponse>($"/api/camps/{_a.CampId}/privacy-policy");

        Assert.Multiple(() =>
        {
            Assert.That(camps.Select(c => (c.Id, c.IsRegistrationOpen)), Is.EqualTo(new[] { (_a.CampId, true) }));
            Assert.That(states, Is.EquivalentTo(new[] { ApplicationStatus.Approved, ApplicationStatus.Approved, ApplicationStatus.PendingCompletion, ApplicationStatus.New }));
            Assert.That(invoices, Is.EquivalentTo(new[] { InvoiceStatus.Paid, InvoiceStatus.Sent }));
            Assert.That(documents, Is.EquivalentTo(new[]
                { ApplicationDocumentStatus.Approved, ApplicationDocumentStatus.Approved, ApplicationDocumentStatus.Rejected, ApplicationDocumentStatus.PendingReview }));
            Assert.That(changes, Is.EqualTo(1));
            Assert.That(guardianAddresses, Has.Count.GreaterThan(4).And.All.StartsWith(_a.Session.Email.Split('@')[0] + "-"),
                "no address of the applications is an account of the sample organization");
            Assert.That(policy!.OrganizerPrivacyPolicyContent, Does.Contain("není právní vzor"));
        });
    }

    // ---------- isolation ----------

    // What an organizer of another organization gets for everything of this one: the same refusals as between two organizers of the tests (AuthzMatrix), on the
    // data the demo makes. Each pair of the two trial organizations and the sample one, both ways.
    [Test]
    public async Task NobodyElse_ReachesTheEventTheApplicationsTheInvoicesAndTheFiles()
    {
        var sampleCampId = await CampOfAsync(_sample);
        foreach (var (who, caller, campId) in new[]
                 {
                     ("B → A", _organizerB, _a.CampId), ("A → B", _organizerA, _b.CampId),
                     ("sample → A", _sample, _a.CampId), ("A → sample", _organizerA, sampleCampId),
                 })
        {
            var ids = await _demo.WithDbAsync(async db => new
            {
                Application = await db.Applications.Where(a => a.CampId == campId && a.SubmittedAt != null).Select(a => a.Id).FirstAsync(),
                Invoice = await db.Invoices.Where(i => i.Application.CampId == campId).Select(i => i.Id).FirstAsync(),
                Document = await db.ApplicationDocuments.Where(d => d.Application.CampId == campId).Select(d => new { d.ApplicationId, d.Id }).FirstAsync(),
            });
            var paths = new[]
            {
                $"/api/camps/{campId}/participants?page=1&pageSize=20",
                $"/api/applications/{ids.Application}/child",
                $"/api/invoices/{ids.Invoice}",
                $"/api/invoices/{ids.Invoice}/file",
                $"/api/applications/{ids.Document.ApplicationId}/documents/{ids.Document.Id}/file",
            };
            foreach (var path in paths)
            {
                var foreign = await caller.Client.GetAsync(path);
                Assert.That((int)foreign.StatusCode, Is.EqualTo(403).Or.EqualTo(404), $"{who}: {path}");
            }
        }

        async Task<Guid> CampOfAsync(ApiSession organizer) =>
            await _demo.WithDbAsync(db => db.ApplicationDocuments.Where(d => d.Application.Camp.OrganizerId == organizer.OrganizerId).Select(d => d.Application.CampId).FirstAsync());
    }

    // The owner reaches the very same addresses, so the refusals above are not a misspelled path.
    [Test]
    public async Task TheOwner_ReachesAllOfIt()
    {
        var ids = await _demo.WithDbAsync(async db => new
        {
            Application = await db.Applications.Where(a => a.CampId == _a.CampId).Select(a => a.Id).FirstAsync(),
            Invoice = await db.Invoices.Where(i => i.Application.CampId == _a.CampId).Select(i => i.Id).FirstAsync(),
            Document = await db.ApplicationDocuments.Where(d => d.Application.CampId == _a.CampId).Select(d => new { d.ApplicationId, d.Id }).FirstAsync(),
        });
        foreach (var path in new[]
                 {
                     $"/api/camps/{_a.CampId}/participants?page=1&pageSize=20",
                     $"/api/applications/{ids.Application}/child",
                     $"/api/invoices/{ids.Invoice}",
                     $"/api/invoices/{ids.Invoice}/file",
                     $"/api/applications/{ids.Document.ApplicationId}/documents/{ids.Document.Id}/file",
                 })
        {
            Assert.That((await _organizerA.Client.GetAsync(path)).StatusCode, Is.EqualTo(HttpStatusCode.OK), path);
        }
    }

    [Test]
    public async Task TheCatalog_StaysTheSampleOrganizations_AndTheEventIsReachedByItsLink()
    {
        var anonymous = _demo.CreateClient();
        var catalog = await anonymous.GetFromJsonAsync<PaginatedResponse<PublicCampListItemResponse>>("/api/camps?page=1&pageSize=50");
        var detail = await anonymous.GetFromJsonAsync<CampDetailResponse>($"/api/camps/{_a.CampId}");
        var sampleOpen = await _demo.WithDbAsync(db => db.Camps.Where(c => c.OrganizerId == _sample.OrganizerId && c.IsRegistrationOpen).Select(c => c.Id).ToListAsync());

        Assert.Multiple(() =>
        {
            Assert.That(catalog!.Items.Select(c => c.Id), Is.EquivalentTo(sampleOpen));
            Assert.That(catalog.TotalCount, Is.EqualTo(sampleOpen.Count));
            Assert.That(detail!.OrganizerName, Is.EqualTo("Skauti od Řeky, z.s."));
        });
    }

    [Test]
    public async Task TheMail_OfATrialOrganization_IsReadByItAlone()
    {
        var ofA = await MailAsync(_organizerA);
        var ofB = await MailAsync(_organizerB);
        var ofSample = await MailAsync(_sample);
        var sampleParent = await _demo.LoginAsync($"rodic1@{DemoAccounts.Domain}", DemoAccounts.Password);
        var foreign = await _organizerB.Client.GetAsync($"/api/demo/emails/{ofA[0].Id}");
        var toTheSampleOrganizer = await _sample.Client.GetAsync($"/api/demo/emails/{ofA[0].Id}");

        Assert.Multiple(async () =>
        {
            Assert.That(ofA, Is.Not.Empty);
            Assert.That(ofA.Select(m => m.Recipients), Has.All.Contains(_a.Session.Email.Split('@')[0]));
            Assert.That(ofB.Select(m => m.Id).Intersect(ofA.Select(m => m.Id)), Is.Empty);
            Assert.That(ofSample, Has.Count.EqualTo(_sampleMailBefore), "the mail of the sample organizer did not change");
            Assert.That(await MailCountAsync(sampleParent), Is.EqualTo(_sampleParentMailBefore), "nor that of its public parent");
            Assert.That(foreign.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(toTheSampleOrganizer.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });

        static async Task<List<DemoEmailListItemResponse>> MailAsync(ApiSession session) =>
            (await session.Client.GetFromJsonAsync<PaginatedResponse<DemoEmailListItemResponse>>("/api/demo/emails?page=1&pageSize=50"))!.Items;
    }

    // A notice to the organizer is a system e-mail without an organizer of its own: the copy still belongs to the one it was sent to, whatever contact
    // address the visitor set, and the sample organizer (whose sign-in is public) does not read the name of the child in it.
    [Test]
    public async Task ANoticeToTheOrganizer_IsReadByHim_NotByTheSampleOrganizer()
    {
        var trial = await CreateAsync(_demo, new CreateDemoOrganizerRequest { OrganizationName = "Oznámení, z.s." });
        var organizer = SessionOf(_demo, trial.Session);
        var profile = (await organizer.Client.GetFromJsonAsync<OrganizerProfileResponse>($"/api/organizers/{organizer.OrganizerId}"))!;
        await CampFlow.EnsureAsync(await organizer.Client.PutAsJsonAsync($"/api/organizers/{organizer.OrganizerId}", new UpdateOrganizerRequest
        {
            OrganizationName = profile.OrganizationName, ContactEmail = "kancelar@example.org", ContactPhone = profile.ContactPhone,
        }), HttpStatusCode.OK, "contact e-mail");
        var parent = await _demo.LoginAsync(trial.ParentEmail, trial.Password);
        var applicationId = await _demo.WithDbAsync(db => db.Applications.Where(a => a.CampId == trial.CampId && a.ParentId == parent.UserId).Select(a => a.Id).SingleAsync());
        await CampFlow.EnsureAsync(await parent.Client.PostAsync($"/api/applications/{applicationId}/cancel", null), HttpStatusCode.OK, "cancel");
        await DispatchAsync();

        const string subject = "Rodič zrušil přihlášku";
        var own = await organizer.Client.GetFromJsonAsync<PaginatedResponse<DemoEmailListItemResponse>>("/api/demo/emails?page=1&pageSize=50");
        var sample = await _sample.Client.GetFromJsonAsync<PaginatedResponse<DemoEmailListItemResponse>>("/api/demo/emails?page=1&pageSize=50");

        Assert.Multiple(() =>
        {
            Assert.That(own!.Items.Count(m => m.Subject.StartsWith(subject)), Is.EqualTo(1));
            Assert.That(sample!.Items.Select(m => m.Subject), Has.None.StartsWith(subject));
        });
    }

    // ---------- the brand ----------

    [Test]
    public async Task TheBrand_IsTheSampleOrganization_ForEverybodyButTheAccountsOfTheTrialOne()
    {
        var anonymous = _demo.CreateClient();
        var parentOfA = await _demo.LoginAsync(_a.ParentEmail, _a.Password);
        var css = await anonymous.GetStringAsync("/api/system/branding.css");
        var manifest = await anonymous.GetStringAsync("/api/system/manifest.webmanifest");
        var toEverybody = await InstanceAsync(anonymous);
        var toSample = await InstanceAsync(_sample.Client);
        var toA = await InstanceAsync(_organizerA.Client);
        var toItsParent = await InstanceAsync(parentOfA.Client);
        var toB = await InstanceAsync(_organizerB.Client);

        Assert.Multiple(() =>
        {
            Assert.That((toEverybody.OrganizationName, toEverybody.ShortName, toEverybody.BrandColor), Is.EqualTo(("Táborníci z Vysočiny, z.s.", "Táborníci", (string?)null)));
            Assert.That(toSample, Is.EqualTo(toEverybody));
            Assert.That((toA.OrganizationName, toA.ShortName, toA.BrandColor, toA.LogoUrl), Is.EqualTo(("Skauti od Řeky, z.s.", "Skauti", "#1A7F4B", (string?)null)));
            Assert.That(toItsParent, Is.EqualTo(toA));
            Assert.That((toB.OrganizationName, toB.ShortName, toB.BrandColor), Is.EqualTo(("Turisté na zkoušku", (string?)null, (string?)null)));
            Assert.That(css, Is.Empty, "the sample organization has the default colours");
            Assert.That(manifest, Does.Contain("\\u00E1born").Or.Contain("Táborníci"));
        });
    }

    [Test]
    public async Task TheLogo_GoesThroughTheEndpointOfTheOrganizer_AndTheGuardOfTheUploads()
    {
        async Task<HttpResponseMessage> UploadAsync(byte[] content, string name, string type)
        {
            var file = new ByteArrayContent(content);
            file.Headers.ContentType = new MediaTypeHeaderValue(type);
            return await _organizerB.Client.PostAsync($"/api/organizers/{_organizerB.OrganizerId}/logo", new MultipartFormDataContent { { file, "file", name } });
        }

        var refused = await UploadAsync("GIF89a"u8.ToArray(), "logo.gif", "image/gif");
        var accepted = await UploadAsync(Tabormat.Tests.TestDoubles.TestImages.Png(2, 2), "logo.png", "image/png");
        var brand = await InstanceAsync(_organizerB.Client);
        var everybody = await InstanceAsync(_demo.CreateClient());

        Assert.Multiple(async () =>
        {
            Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await refused.ErrorAsync(), Is.EqualTo(DemoUploadSniff.RejectedMessage));
            Assert.That(accepted.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(brand.LogoUrl, Does.StartWith($"/api/organizers/{_organizerB.OrganizerId}/logo?v="));
            Assert.That(everybody.LogoUrl, Is.Null);
        });
    }

    // ---------- the limits ----------

    [Test]
    public async Task AnInvalidRequest_IsRefused_WithTheMessagesOfTheProfile()
    {
        var response = await _demo.CreateClient().PostAsJsonAsync(Path, new CreateDemoOrganizerRequest { OrganizationName = "A", BrandColor = "zelená" });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        var body = await response.Content.ReadAsStringAsync();
        Assert.That(body, Does.Contain("OrganizationName").And.Contain("BrandColor"));
    }

    [Test]
    public async Task AFullDemo_SaysWhatToDo_AndMakesNothing()
    {
        await using var database = new IsolatedDatabase("demo_organizers_cap");
        using var demo = Host(database, new() { ["Demo:MaxTrialOrganizers"] = "1" });
        await CreateAsync(demo, new CreateDemoOrganizerRequest { OrganizationName = "První" });
        var before = await DemoSeederTests.CountAsync(demo);

        var response = await demo.CreateClient().PostAsJsonAsync(Path, new CreateDemoOrganizerRequest { OrganizationName = "Druhá" });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(await response.ErrorAsync(), Is.EqualTo(DemoTrialOrganizerService.FullError));
        Assert.That(await DemoSeederTests.CountAsync(demo), Is.EqualTo(before));
    }

    // The visitors who come at once are made one after another, so the cap holds exactly.
    [Test]
    public async Task TheCap_HoldsForVisitorsWhoComeAtOnce()
    {
        await using var database = new IsolatedDatabase("demo_organizers_race");
        using var demo = Host(database, new() { ["Demo:MaxTrialOrganizers"] = "2" });
        _ = demo.Services;

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(i =>
            demo.CreateClient().PostAsJsonAsync(Path, new CreateDemoOrganizerRequest { OrganizationName = $"Najednou {i}" })));

        Assert.That(responses.Count(r => r.StatusCode == HttpStatusCode.Created), Is.EqualTo(2));
        Assert.That(responses.Count(r => r.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.ServiceUnavailable), Is.EqualTo(2));
        Assert.That((await DemoSeederTests.CountAsync(demo)).Organizers, Is.EqualTo(3));
    }

    [Test]
    public async Task OneNetwork_MakesOnlyAFew_AndAnotherOneIsNotHeldByIt()
    {
        await using var database = new IsolatedDatabase("demo_organizers_limit");
        using var demo = Host(database, new() { ["Demo:TrialOrganizersPerHour"] = "1" });
        async Task<HttpResponseMessage> FromAsync(string ip)
        {
            var client = demo.CreateClient();
            client.DefaultRequestHeaders.Add(TabormatApiFactory.ClientIpHeader, ip);
            return await client.PostAsJsonAsync(Path, new CreateDemoOrganizerRequest { OrganizationName = "Odkudkoli" });
        }

        var first = await FromAsync("203.0.113.7");
        var second = await FromAsync("203.0.113.7");
        var elsewhere = await FromAsync("203.0.113.8");

        Assert.Multiple(async () =>
        {
            Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
            Assert.That(await second.ErrorAsync(), Is.EqualTo(DemoOrganizersRateLimit.Error));
            Assert.That(second.Headers.RetryAfter?.Delta, Is.GreaterThan(TimeSpan.Zero));
            Assert.That(elsewhere.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        });
    }

    [Test]
    public async Task OutsideADemo_ItIsAlwaysA404_WhateverTheRequestSays()
    {
        using var ordinary = new TabormatApiFactory(new() { ["Demo:TrialOrganizersPerHour"] = "1" });
        var client = ordinary.CreateClient();
        for (var i = 0; i < 3; i++)
        {
            var valid = await client.PostAsJsonAsync(Path, new CreateDemoOrganizerRequest { OrganizationName = "Ostrá instance" });
            var invalid = await client.PostAsJsonAsync(Path, new { });

            Assert.That(valid.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(await valid.ErrorAsync(), Is.EqualTo(DemoTexts.OnlyOnTheDemo));
            Assert.That(invalid.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "404 before the body is read");
        }
    }

    // ---------- all or nothing ----------

    // The last thing the making writes is the change request of the parent: refused by the database, so everything before it is done by then.
    [Test]
    public async Task AFailureHalfWay_LeavesNothingBehind_AndTheNextVisitorIsMade()
    {
        await using var database = new IsolatedDatabase("demo_organizers_failure");
        using var demo = Host(database);
        static List<string> Files(string folder) => Directory.Exists(folder) ? [.. Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories).Order()] : [];
        var before = await DemoSeederTests.CountAsync(demo);
        var outboxBefore = await demo.WithDbAsync(db => db.EmailOutboxMessages.CountAsync());
        var filesBefore = Files(demo.UploadsPath);
        Assert.That(filesBefore, Is.Not.Empty, "the sample data has documents and invoices on the disk");
        await demo.WithDbAsync(db => db.Database.ExecuteSqlRawAsync("""ALTER TABLE "ApplicationChangeRequests" ADD CONSTRAINT refuse CHECK (false) NOT VALID"""));

        var failed = await demo.CreateClient().PostAsJsonAsync(Path, new CreateDemoOrganizerRequest { OrganizationName = "Smůla" });

        Assert.That(failed.StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError));
        Assert.That(await DemoSeederTests.CountAsync(demo), Is.EqualTo(before));
        Assert.That(await demo.WithDbAsync(db => db.EmailOutboxMessages.CountAsync()), Is.EqualTo(outboxBefore));
        Assert.That(Files(demo.UploadsPath).Except(filesBefore).Where(File.Exists), Is.Empty);

        await demo.WithDbAsync(db => db.Database.ExecuteSqlRawAsync("""ALTER TABLE "ApplicationChangeRequests" DROP CONSTRAINT refuse"""));
        var next = await CreateAsync(demo, new CreateDemoOrganizerRequest { OrganizationName = "Štěstí" });
        Assert.That(next.Session.OrganizerId, Is.Not.Null);
    }

    // ---------- the reset and the next start ----------

    [Test]
    public async Task TheNextStart_KeepsTheTrialOrganizations_AndTheNightlyResetDeletesThem()
    {
        await using var database = new IsolatedDatabase("demo_organizers_reset");
        CreateDemoOrganizerResponse trial;
        using (var demo = Host(database))
        {
            trial = await CreateAsync(demo, new CreateDemoOrganizerRequest { OrganizationName = "Do zítřka" });
        }

        using var next = Host(database);
        var back = await next.LoginAsync(trial.Session.Email, trial.Password);
        Assert.That(back.OrganizerId, Is.EqualTo(trial.Session.OrganizerId), "the demo starts over a database with trial organizations and keeps them");

        Assert.That(await DemoReset.RunAsync(next.Services), Is.EqualTo(DemoReset.Done));
        Assert.That(await DemoSeederTests.CountAsync(next), Is.EqualTo(DemoSeederTests.Expected));
        var gone = await next.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest { Email = trial.Session.Email, Password = trial.Password });
        Assert.That(gone.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }
}
