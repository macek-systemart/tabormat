using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.IntegrationTests.Mcp;
using Tabormat.Application.Services;

namespace Tabormat.Api.IntegrationTests;

// An instance with one organization speaks for it (phase 6, WP-5): the subject, the title and the header of the account e-mail a parent gets, the name of the MCP resource
// an AI application shows, the title of the error page of its sign-in and the warning of a client that calls itself after the organization. The shared database of the other
// tests has several organizations, so the neutral brand ("Tabormat") is all they see; this class has a database of its own with one.
[TestFixture]
public class InstanceBrandTextsTests
{
    private const string Organization = "IT Tábory z.s.";

    private IsolatedDatabase _database = null!;
    private McpTestHost _host = null!;
    private ApiSession _organizer = null!;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _database = new IsolatedDatabase("brand_texts");
        _host = new McpTestHost(new Dictionary<string, string?> { [_database.Setting.Key] = _database.Setting.Value });
        _organizer = await _host.Factory.RegisterOrganizerAsync();
    }

    [OneTimeTearDown]
    public async Task TearDown()
    {
        _host.Dispose();
        await _database.DisposeAsync();
    }

    [Test]
    public async Task TheAccountEmailOfAParent_NamesTheOrganization_InTheSubjectTheTitleAndTheHeader()
    {
        var parent = await _host.Factory.RegisterParentAsync();

        var mail = _host.Factory.EmailQueue.RegistrationEmailsTo(parent.Email).Single(m => m.TemplateCode == EmailVerificationService.CodeTemplate);

        Assert.Multiple(() =>
        {
            Assert.That(mail.Subject, Is.EqualTo($"{Organization} – ověřte svůj e-mail"));
            Assert.That(mail.Body, Does.Contain($"<title>{EmailHtml.Encode(Organization)}</title>"));
            Assert.That(AccountEmailHeader.Of(mail.Body), Is.EqualTo(EmailHtml.Encode(Organization)));
            Assert.That(mail.Body, Does.Contain("S pozdravem").And.Not.Contain("v Tabormatu"));
        });
    }

    [Test]
    public async Task TheMetadataOfTheMcpResource_NameTheOrganization()
    {
        var metadata = await _host.Factory.CreateClient().GetFromJsonAsync<JsonObject>("/.well-known/oauth-protected-resource/mcp");

        Assert.That(metadata!["resource_name"]!.GetValue<string>(), Is.EqualTo(Organization), "the name of the connector in the AI application, not the software");
    }

    [Test]
    public async Task TheErrorPageOfTheSignIn_NamesTheOrganization_EncodedInItsTitle()
    {
        var response = await _host.NoRedirect.GetAsync("/oauth/authorize");

        var page = await response.Content.ReadAsStringAsync();
        Assert.That(page, Does.Contain($"<title>Připojení aplikace – {System.Text.Encodings.Web.HtmlEncoder.Default.Encode(Organization)}</title>"));
    }

    // The connector of the instance bears the name of the organization in the AI application, so a client of that name is warned of as one that poses as a vendor.
    [Test]
    public async Task AClientNamedAfterTheOrganization_IsPosing_EvenWithTheCallbackOfAVendor()
    {
        var oauth = new OAuthClientHelper(_host, "https://claude.ai/api/mcp/auth_callback");
        var clientId = await oauth.RegisterAsync(name: "IT Tabory z.s. – asistent");
        var requestId = OAuthClientHelper.RequestIdOf(await oauth.AuthorizeAsync(clientId, OAuthClientHelper.NewVerifier()));

        var consent = (await _organizer.Client.GetFromJsonAsync<JsonObject>($"/api/oauth/requests/{requestId}"))!;

        Assert.Multiple(() =>
        {
            Assert.That(consent["unverifiedVendorName"]!.GetValue<bool>(), Is.True);
            Assert.That(consent["namedVendor"]!.GetValue<string>(), Is.EqualTo(Organization));
        });
    }

    [Test]
    public async Task AClientWithAnotherName_IsNoSign()
    {
        var clientId = await new OAuthClientHelper(_host).RegisterAsync(name: "My assistant");
        var requestId = OAuthClientHelper.RequestIdOf(await new OAuthClientHelper(_host).AuthorizeAsync(clientId, OAuthClientHelper.NewVerifier()));

        var consent = (await _organizer.Client.GetFromJsonAsync<JsonObject>($"/api/oauth/requests/{requestId}"))!;

        Assert.That(consent["unverifiedVendorName"]!.GetValue<bool>(), Is.False);
    }
}
