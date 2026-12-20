using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Tabormat.Api.Demo;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Security;
using Tabormat.Infrastructure.Demo;
using Tabormat.Infrastructure.OAuth;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// The guards of the public demo on the real pipeline: what a demo refuses ([DemoBlocked]), the sweep that keeps every endpoint that would reach a
// server a visitor names refused, the mail servers, the uploads, the X-Robots-Tag and the sign-in of the published accounts. The demo has a database of its
// own. Its callers cannot be made there (a demo registers nobody), so an ordinary host on the same database signs them up first; their addresses are in the
// demo domain (Sessions.UniqueEmail), as a demo requires.
public partial class DemoGuardTests
{
    /// <summary>A demo that also serves the static web assets of the referenced frontend (a host of the tests does not by itself).</summary>
    private sealed class DemoFactory(Dictionary<string, string?> overrides, Action<IServiceCollection>? configureServices = null) : TabormatApiFactory(overrides, configureServices)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseStaticWebAssets();
        }
    }

    /// <summary>Counts the metadata documents of AI clients a host would download (the address is the <c>client_id</c> a visitor sends) and downloads none.</summary>
    private sealed class CountingMetadataFetcher : IClientMetadataFetcher
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public Task<ClientMetadataFetch> FetchAsync(string clientIdUrl, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _count);
            return Task.FromResult(ClientMetadataFetch.Unavailable());
        }
    }

    private const string WrongPassword = "Spatne-Heslo-123!";

    private IsolatedDatabase _database = null!;
    private TabormatApiFactory _ordinary = null!;
    private DemoFactory _demo = null!;
    private readonly CountingMetadataFetcher _ordinaryFetches = new();
    private readonly CountingMetadataFetcher _demoFetches = new();
    private ApiSession _organizer = null!;
    private ApiSession _parent = null!;
    private string _capParentEmail = null!;
    private string _lockParentEmail = null!;
    private Guid _applicationId;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _database = new IsolatedDatabase("demo_guards");
        _ordinary = new TabormatApiFactory(new Dictionary<string, string?> { [_database.Setting.Key] = _database.Setting.Value },
            services => services.AddSingleton<IClientMetadataFetcher>(_ordinaryFetches));
        var organizer = await _ordinary.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync(c => c.Capacity = 100);
        var parent = await _ordinary.RegisterParentAsync();
        _applicationId = await parent.SubmitNewApplicationAsync(campId);
        _capParentEmail = (await _ordinary.RegisterParentAsync()).Email;
        _lockParentEmail = (await _ordinary.RegisterParentAsync()).Email;

        _demo = new DemoFactory(new Dictionary<string, string?>
        {
            [_database.Setting.Key] = _database.Setting.Value,
            ["Demo:Enabled"] = "true",
            ["Instance:AllowMultipleOrganizers"] = "false",
        }, services => services.AddSingleton<IClientMetadataFetcher>(_demoFetches));
        _organizer = await _demo.LoginAsync(organizer.Email, Sessions.Password);
        _parent = await _demo.LoginAsync(parent.Email, Sessions.Password);
    }

    [OneTimeTearDown]
    public async Task TearDown()
    {
        _demo.Dispose();
        _ordinary.Dispose();
        await _database.DisposeAsync();
    }

    private static HttpRequestMessage Request(HttpMethod method, string path, bool withBody) =>
        new(method, path) { Content = withBody ? JsonContent.Create(new { }) : null };

    // ---------- the endpoints a demo refuses ----------

    // Each endpoint with a caller that passes its policy (the refusal comes after the authorization), so the status alone would not tell
    // a demo refusal from a refusal of the role; the Czech sentence does.
    [Test]
    public async Task EveryEndpointADemoRefuses_AnswersItsCzechSentence()
    {
        var anonymous = _demo.CreateClient();
        var organizer = _organizer.Client;
        var mail = $"/api/organizers/{_organizer.OrganizerId}/mail-settings";
        var blocked = new (string Caller, HttpClient Client, HttpMethod Method, string Path, string Message)[]
        {
            ("anonymous", anonymous, HttpMethod.Post, "/api/auth/register", DemoTexts.Accounts),
            ("anonymous", anonymous, HttpMethod.Post, "/api/auth/verify-email", DemoTexts.Accounts),
            ("anonymous", anonymous, HttpMethod.Post, "/api/auth/resend-code", DemoTexts.Accounts),
            ("anonymous", anonymous, HttpMethod.Post, "/api/auth/forgot-password", DemoTexts.Accounts),
            ("anonymous", anonymous, HttpMethod.Post, "/api/auth/reset-password", DemoTexts.Accounts),
            ("organizer", organizer, HttpMethod.Post, "/api/auth/change-password", DemoTexts.Accounts),
            ("parent", _parent.Client, HttpMethod.Delete, "/api/account", DemoTexts.Accounts),
            ("anonymous", anonymous, HttpMethod.Post, "/api/auth/google/start", DemoTexts.Accounts),
            ("anonymous", anonymous, HttpMethod.Post, "/api/auth/google/complete", DemoTexts.Accounts),
            ("parent", _parent.Client, HttpMethod.Post, "/api/account/password", DemoTexts.Accounts),
            ("parent", _parent.Client, HttpMethod.Put, "/api/account/profile", DemoTexts.Accounts),
            ("parent", _parent.Client, HttpMethod.Post, "/api/account/contact-email/code", DemoTexts.Accounts),
            ("parent", _parent.Client, HttpMethod.Put, "/api/account/contact-email", DemoTexts.Accounts),
            ("parent", _parent.Client, HttpMethod.Delete, "/api/account/contact-email", DemoTexts.Accounts),
            ("parent", _parent.Client, HttpMethod.Post, "/api/account/external-logins/google", DemoTexts.Accounts),
            ("parent", _parent.Client, HttpMethod.Post, "/api/account/external-logins/google/complete", DemoTexts.Accounts),
            ("parent", _parent.Client, HttpMethod.Delete, "/api/account/external-logins/google", DemoTexts.Accounts),
            ("anonymous", anonymous, HttpMethod.Post, "/api/auth/passkey/options", DemoTexts.Accounts),
            ("anonymous", anonymous, HttpMethod.Post, "/api/auth/passkey/complete", DemoTexts.Accounts),
            ("parent", _parent.Client, HttpMethod.Post, "/api/account/passkeys/options", DemoTexts.Accounts),
            ("parent", _parent.Client, HttpMethod.Post, "/api/account/passkeys", DemoTexts.Accounts),
            ("parent", _parent.Client, HttpMethod.Delete, $"/api/account/passkeys/{Guid.NewGuid()}", DemoTexts.Accounts),
            ("organizer", organizer, HttpMethod.Post, $"/api/organizers/{_organizer.OrganizerId}/parent-erasure", DemoTexts.ParentErasure),
            ("organizer", organizer, HttpMethod.Put, mail, DemoTexts.MailSettings),
            ("organizer", organizer, HttpMethod.Post, $"{mail}/smtp-test", DemoTexts.MailSettings),
            ("organizer", organizer, HttpMethod.Put, $"{mail}/mailbox", DemoTexts.MailSettings),
            ("organizer", organizer, HttpMethod.Delete, $"{mail}/mailbox", DemoTexts.MailSettings),
            ("organizer", organizer, HttpMethod.Post, $"{mail}/mailbox/test", DemoTexts.MailSettings),
            ("organizer", organizer, HttpMethod.Post, $"{mail}/mailbox/poll-now", DemoTexts.MailSettings),
            ("organizer", organizer, HttpMethod.Put, $"/api/organizers/{_organizer.OrganizerId}/home-page", DemoTexts.HomePage),
            ("organizer", organizer, HttpMethod.Post, "/api/api-keys", DemoTexts.ApiKeys),
            ("organizer", organizer, HttpMethod.Post, "/api/team/invitations", DemoTexts.Team),
            ("organizer", organizer, HttpMethod.Delete, $"/api/team/invitations/{Guid.NewGuid()}", DemoTexts.Team),
            ("organizer", organizer, HttpMethod.Put, $"/api/team/members/{Guid.NewGuid()}", DemoTexts.Team),
            ("organizer", organizer, HttpMethod.Delete, $"/api/team/members/{Guid.NewGuid()}", DemoTexts.Team),
            ("anonymous", anonymous, HttpMethod.Post, "/api/team/invitations/accept", DemoTexts.Team),
            ("organizer", organizer, HttpMethod.Put, "/api/instance/sign-in", DemoTexts.SignIn),
            ("organizer", organizer, HttpMethod.Delete, "/api/instance/sign-in", DemoTexts.SignIn),
            ("anonymous", anonymous, HttpMethod.Post, "/api/setup/smtp-test", DemoBlockedAttribute.DefaultMessage),
            ("anonymous", anonymous, HttpMethod.Post, "/api/setup/complete", DemoBlockedAttribute.DefaultMessage),
        };

        foreach (var (caller, client, method, path, message) in blocked)
        {
            var response = await client.SendAsync(Request(method, path, withBody: method != HttpMethod.Delete || path == "/api/account"));

            Assert.Multiple(async () =>
            {
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), $"{method} {path} ({caller})");
                Assert.That(await response.ErrorAsync(), Is.EqualTo(message), $"{method} {path} ({caller})");
            });
        }
    }

    // The sign-in of the published accounts and every read stay: a demo is to be tried.
    [Test]
    public async Task TheDemo_StillSignsIn_AndReadsTheMailSettings()
    {
        var mailbox = await _organizer.Client.GetAsync($"/api/organizers/{_organizer.OrganizerId}/mail-settings/mailbox");
        var settings = await _organizer.Client.GetAsync($"/api/organizers/{_organizer.OrganizerId}/mail-settings");

        Assert.Multiple(() =>
        {
            Assert.That(mailbox.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(settings.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        });
    }

    [GeneratedRegex("smtp|mailbox|backup|deploy-hook|webhook", RegexOptions.IgnoreCase)]
    private static partial Regex ReachesAServerAVisitorNames();

    // The reads among them that a demo keeps, each with its reason.
    private static readonly Dictionary<string, string> ReadsTheDemoKeeps = new(StringComparer.OrdinalIgnoreCase)
    {
        ["GET api/Organizers/{organizerId}/mail-settings/mailbox"] = "the read-only card of the mail settings shows the stored mailbox; it connects nowhere",
    };

    // What the sweep must find today (the SMTP of the organizer and of the setup, the mailbox).
    private static readonly string[] KnownToReachAServer =
    [
        "POST api/Organizers/{organizerId}/mail-settings/smtp-test",
        "PUT api/Organizers/{organizerId}/mail-settings/mailbox",
        "DELETE api/Organizers/{organizerId}/mail-settings/mailbox",
        "POST api/Organizers/{organizerId}/mail-settings/mailbox/test",
        "POST api/Organizers/{organizerId}/mail-settings/mailbox/poll-now",
        "POST api/setup/smtp-test",
    ];

    // Rule of the demo: it sends no request from the server to an address a visitor typed (SMTP, mailbox, deploy hook, webhooks) and hands out no
    // backup. Every endpoint of such a path carries [DemoBlocked], whatever its method (a download of a backup may be a GET), unless it is a named read.
    [Test]
    public void EveryEndpointThatCouldReachAServerAVisitorNames_IsRefusedOnTheDemo()
    {
        var matched = _demo.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText is { } route && ReachesAServerAVisitorNames().IsMatch(route))
            .SelectMany(e => (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["*"])
                .Select(method => (Name: $"{method} {e.RoutePattern.RawText}", Blocked: e.Metadata.GetMetadata<DemoBlockedAttribute>() is not null)))
            .ToList();

        Assert.Multiple(() =>
        {
            Assert.That(matched.Where(e => e.Blocked).Select(e => e.Name), Is.SupersetOf(KnownToReachAServer),
                "the sweep finds the endpoints of the SMTP and the mailbox (it is not vacuous)");
            Assert.That(matched.Where(e => !e.Blocked && !ReadsTheDemoKeeps.ContainsKey(e.Name)).Select(e => e.Name), Is.Empty,
                "an endpoint that could reach a server a visitor names must be [DemoBlocked] (or a read named in ReadsTheDemoKeeps)");
            Assert.That(ReadsTheDemoKeeps.Keys, Is.SubsetOf(matched.Select(e => e.Name)), "a named read that no longer exists is taken off the list");
        });
    }

    // The one anonymous request left that makes the server fetch an address a visitor names: the client_id of an AI client (a metadata document, CIMD) at
    // /oauth/authorize. The sweep above does not see it (the OAuth endpoints are no controllers); the MCP gate of the demo answers 404 before anything is
    // looked up. The same requests on an ordinary host reach the fetcher, so the count of the demo is not zero by accident.
    [Test]
    public async Task TheDemo_FetchesNoMetadataOfAnAiClient_AndAnswersEveryWayInOfMcpWith404()
    {
        const string authorize = "/oauth/authorize?response_type=code&client_id=https%3A%2F%2Fx.example%2Fc&redirect_uri=http%3A%2F%2F127.0.0.1%3A8123%2Fcb"
            + "&code_challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM&code_challenge_method=S256&scope=tabormat.read&state=s";
        static HttpRequestMessage Register() => new(HttpMethod.Post, "/oauth/register")
        {
            Content = JsonContent.Create(new { client_name = "Návštěvník", redirect_uris = new[] { "http://127.0.0.1:8123/cb" }, logo_uri = "https://x.example/logo.png" }),
        };

        var ordinary = _ordinary.CreateClient(new() { AllowAutoRedirect = false });
        var ordinaryAuthorize = await ordinary.GetAsync(authorize);
        var demo = _demo.CreateClient(new() { AllowAutoRedirect = false });
        var ways = new (string What, HttpResponseMessage Response)[]
        {
            ("authorize", await demo.GetAsync(authorize)),
            ("register", await demo.SendAsync(Register())),
            ("metadata of the resource", await demo.GetAsync("/.well-known/oauth-protected-resource")),
            ("metadata of the resource of /mcp", await demo.GetAsync("/.well-known/oauth-protected-resource/mcp")),
            ("metadata of the authorization server", await demo.GetAsync("/.well-known/oauth-authorization-server")),
            ("MCP", await demo.PostAsync("/mcp", JsonContent.Create(new { jsonrpc = "2.0", id = 1, method = "tools/list" }))),
        };

        Assert.Multiple(async () =>
        {
            Assert.That(_ordinaryFetches.Count, Is.GreaterThan(0), $"the ordinary host fetches the metadata of the client_id ({ordinaryAuthorize.StatusCode})");
            foreach (var (what, response) in ways)
            {
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), what);
                Assert.That(await response.ErrorAsync(), Is.EqualTo(Tabormat.Api.Mcp.McpAvailabilityMiddleware.Error), what);
            }

            Assert.That(_demoFetches.Count, Is.Zero, "the demo fetched no address a visitor named");
        });
    }

    [GeneratedRegex("^(New|Login)?Email$", RegexOptions.IgnoreCase)]
    private static partial Regex NamesTheLoginEmail();

    // The endpoints whose request carries an e-mail of an account: each only names an account (or creates one) and none changes User.Email of an existing
    // account; the ones a demo must not run are [DemoBlocked]. There is no endpoint that changes the e-mail of an account; one that comes must be added here
    // after a look at what it does on a demo.
    private static readonly Dictionary<string, string> EmailOfAnAccountInTheRequest = new(StringComparer.OrdinalIgnoreCase)
    {
        ["POST api/account/contact-email/code"] = "sends a code for a contact mailbox, never a login address change (refused on a demo)",
        ["PUT api/account/contact-email"] = "updates verified organizer mail routing only (refused on a demo)",
        ["POST api/Auth/register"] = "creates an account (refused on a demo)",
        ["POST api/team/invitations"] = "invites a new or former member (refused on a demo)",
        ["POST api/Auth/verify-email"] = "verifies the account of the e-mail (refused on a demo)",
        ["POST api/Auth/resend-code"] = "a new code for the account of the e-mail (refused on a demo)",
        ["POST api/Auth/login"] = "signs in with the e-mail",
        ["POST api/Auth/forgot-password"] = "a link to the account of the e-mail (refused on a demo)",
    };

    [Test]
    public void NoEndpoint_ChangesTheEmailOfAnAccount()
    {
        var actions = _demo.Services.GetRequiredService<IActionDescriptorCollectionProvider>().ActionDescriptors.Items.OfType<ControllerActionDescriptor>();
        var withAnEmail = actions
            .Where(a => a.Parameters.Any(p => p.ParameterType.GetProperties().Any(property => NamesTheLoginEmail().IsMatch(property.Name))))
            .Select(a => $"{a.ActionConstraints?.OfType<Microsoft.AspNetCore.Mvc.ActionConstraints.HttpMethodActionConstraint>().SelectMany(c => c.HttpMethods).FirstOrDefault()} {a.AttributeRouteInfo?.Template}")
            .ToList();

        Assert.That(withAnEmail, Is.EquivalentTo(EmailOfAnAccountInTheRequest.Keys),
            "a request with the e-mail of an account: does it change User.Email? On a demo it must not (DemoBlocked)");
    }

    // ---------- the mail servers and the mailbox ----------

    [Test]
    public void TheDemo_LetsNoMailServerThrough_AnOrdinaryInstanceChecksThem()
    {
        Assert.Multiple(() =>
        {
            Assert.That(_demo.Services.GetRequiredService<IExternalMailHostPolicy>(), Is.InstanceOf<DemoExternalMailHostPolicy>());
            Assert.That(_ordinary.Services.GetRequiredService<IExternalMailHostPolicy>(), Is.InstanceOf<ExternalMailHostPolicy>());
        });
    }

    // ---------- X-Robots-Tag ----------

    [GeneratedRegex("""(?:src|href)="(?<path>_framework/dotnet\.[A-Za-z0-9]+\.js)""")]
    private static partial Regex TheRuntime();

    // Every response of a demo, the page and the files of the frontend (they end the pipeline themselves), the API, its 404 and its 401.
    [Test]
    public async Task EveryResponseOfTheDemo_TellsSearchEnginesToKeepAway()
    {
        var anonymous = _demo.CreateClient();
        var index = await (await anonymous.GetAsync("/")).Content.ReadAsStringAsync();
        var runtime = TheRuntime().Match(index);
        Assert.That(runtime.Success, Is.True, "index.html names the fingerprinted runtime");

        var responses = new (string What, HttpResponseMessage Response, HttpStatusCode Status)[]
        {
            ("the page", await anonymous.GetAsync("/"), HttpStatusCode.OK),
            ("index.html", await anonymous.GetAsync("/index.html"), HttpStatusCode.OK),
            ("a route of the application", await anonymous.GetAsync("/auth/login"), HttpStatusCode.OK),
            ("a file of the runtime", await anonymous.GetAsync("/" + runtime.Groups["path"].Value), HttpStatusCode.OK),
            ("the features of the instance", await anonymous.GetAsync("/api/system/features"), HttpStatusCode.OK),
            ("an unknown path of the API, anonymous", await anonymous.GetAsync("/api/x"), HttpStatusCode.Unauthorized),
            ("an unknown path of the API, signed in", await _organizer.Client.GetAsync("/api/x"), HttpStatusCode.NotFound),
            ("a refusal of the demo", await anonymous.PostAsJsonAsync("/api/auth/register", new { }), HttpStatusCode.Forbidden),
        };

        Assert.Multiple(() =>
        {
            foreach (var (what, response, status) in responses)
            {
                Assert.That(response.StatusCode, Is.EqualTo(status), what);
                Assert.That(response.Headers.TryGetValues(DemoHeadersMiddleware.RobotsTagHeader, out var values) ? values : [],
                    Is.EqualTo(new[] { "noindex, nofollow" }), what);
            }
        });
    }

    [Test]
    public async Task AnOrdinaryInstance_HasNoRobotsTag()
    {
        var response = await _ordinary.CreateClient().GetAsync("/api/system/features");

        Assert.That(response.Headers.Contains(DemoHeadersMiddleware.RobotsTagHeader), Is.False);
    }

    // ---------- the uploads ----------

    private static byte[] PdfOf(int length)
    {
        var bytes = new byte[length];
        "%PDF-1.4\n"u8.CopyTo(bytes);
        return bytes;
    }

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D];

    // A .docx is a zip (PK\x03\x04).
    private static readonly byte[] Zip = [0x50, 0x4B, 0x03, 0x04, 0x14, 0, 0, 0, 0x08, 0];

    private static MultipartFormDataContent FileForm(string fileName, byte[] bytes, string field = "file", string contentType = "application/pdf")
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(file, field, fileName);
        return form;
    }

    private Task<HttpResponseMessage> AddFileAsync(string fileName, byte[] bytes) =>
        _organizer.Client.PostAsync($"/api/applications/{_applicationId}/files", FileForm(fileName, bytes));

    [Test]
    public async Task AFileOfTheApplication_OfOneMegabyte_IsSaved()
    {
        var response = await AddFileAsync("potvrzeni.pdf", PdfOf(1024 * 1024));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), await response.Content.ReadAsStringAsync());
    }

    [Test]
    public async Task AFileOverTwoMegabytes_IsTooLarge()
    {
        var response = await AddFileAsync("velky.pdf", PdfOf(2_500_000));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.RequestEntityTooLarge));
        Assert.That(await response.ErrorAsync(), Is.EqualTo(DemoUploadSniff.RejectedMessage));
    }

    [Test]
    public async Task AFileOfAnotherType_OrNotWhatItsNameSays_IsRefused()
    {
        var docx = await AddFileAsync("smlouva.docx", Zip);
        var pngNamedPdf = await AddFileAsync("potvrzeni.pdf", Png);

        Assert.Multiple(async () =>
        {
            Assert.That(docx.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await docx.ErrorAsync(), Is.EqualTo(DemoUploadSniff.RejectedMessage));
            Assert.That(pngNamedPdf.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await pngNamedPdf.ErrorAsync(), Is.EqualTo(DemoUploadSniff.RejectedMessage));
        });
    }

    private static MultipartFormDataContent BulkEmail(params (string Name, byte[] Bytes)[] attachments)
    {
        var content = new MultipartFormDataContent
        {
            { new StringContent(Guid.NewGuid().ToString()), "ApplicationIds" },
            { new StringContent("Pokyny k táboru"), "Subject" },
            { new StringContent("V příloze posíláme pokyny."), "Body" }
        };
        foreach (var (name, bytes) in attachments)
        {
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            content.Add(file, "attachments", name);
        }

        return content;
    }

    // The attachments of a bulk e-mail bypass the storage of the files; the filter of the demo holds them too.
    [Test]
    public async Task AnAttachmentOfABulkEmail_OfAnotherType_IsRefused()
    {
        var response = await _organizer.Client.PostAsync($"/api/camps/{Guid.NewGuid()}/participants/bulk-email", BulkEmail(("archiv.zip", Zip)));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.ErrorAsync(), Is.EqualTo(DemoUploadSniff.RejectedMessage));
    }

    // The limit of 2 MB is one of each file, not of the form: two PDFs of 1.5 MB pass the demo (the unknown event answers 404 after it).
    [Test]
    public async Task TheLimit_IsOneOfEachFile()
    {
        var response = await _organizer.Client.PostAsync($"/api/camps/{Guid.NewGuid()}/participants/bulk-email",
            BulkEmail(("pokyny.pdf", PdfOf(1_500_000)), ("mapa.pdf", PdfOf(1_500_000))));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), await response.Content.ReadAsStringAsync());
    }

    [Test]
    public void TheDemo_ReadsARequestBodyOfAtMostTenMegabytes()
    {
        var limits = _demo.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value.Limits;

        Assert.That(limits.MaxRequestBodySize, Is.EqualTo(10 * 1024 * 1024));
    }

    // ---------- the sign-in of the published accounts ----------

    private async Task<HttpResponseMessage> LoginFromAsync(string email, string password, string network)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new LoginRequest { Email = email, Password = password }) };
        request.Headers.Add(TabormatApiFactory.ClientIpHeader, network);
        return await _demo.CreateClient().SendAsync(request);
    }

    // A13: the cap of an account across all networks (20 failures) is not counted on a demo, or any visitor would lock the published account for everybody.
    [Test]
    public async Task FailuresFromManyNetworks_DoNotLockADemoAccount()
    {
        for (var i = 1; i <= 25; i++)
        {
            var failure = await LoginFromAsync(_capParentEmail, WrongPassword, $"198.51.100.{i}");
            Assert.That(failure.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized), $"attempt {i}");
        }

        var login = await LoginFromAsync(_capParentEmail, Sessions.Password, "198.51.100.200");

        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.OK), await login.Content.ReadAsStringAsync());
    }

    // The lock of a network stays: five failures from one network lock it for the account, the right password from another network still signs in.
    [Test]
    public async Task TheLockOfANetwork_HoldsOnTheDemo()
    {
        for (var i = 1; i <= 5; i++)
        {
            await LoginFromAsync(_lockParentEmail, WrongPassword, "203.0.113.77");
        }

        var locked = await LoginFromAsync(_lockParentEmail, Sessions.Password, "203.0.113.77");
        var elsewhere = await LoginFromAsync(_lockParentEmail, Sessions.Password, "203.0.113.78");

        Assert.Multiple(() =>
        {
            Assert.That(locked.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized), "the locked network");
            Assert.That(elsewhere.StatusCode, Is.EqualTo(HttpStatusCode.OK), "another network");
        });
    }
}
