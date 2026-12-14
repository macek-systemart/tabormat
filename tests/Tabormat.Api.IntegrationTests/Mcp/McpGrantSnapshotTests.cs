using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Models;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// A grant keeps what the user saw when consenting (D-120, B-370): the name of the application, whether it was a verified vendor, where its data came from and the host the code
/// went to. A client known by a metadata document may later rename itself or move its addresses, and the operator may change the list of verified hosts; the list of connected
/// applications, the e-mail about the connection and the audit say what the user approved, not what is true by the time they are read.
/// </summary>
[TestFixture]
public class McpGrantSnapshotTests
{
    private McpTestHost _host = null!;
    private OAuthClientHelper _oauth = null!;

    [SetUp]
    public void SetUp()
    {
        _host = new McpTestHost();
        _oauth = new OAuthClientHelper(_host);
    }

    [TearDown]
    public void TearDown() => _host.Dispose();

    private async Task WithDbAsync(Func<TabormatDbContext, Task> action)
    {
        await using var scope = _host.Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<TabormatDbContext>());
    }

    private async Task<McpGrantResponse> ListedAsync(ApiSession user) =>
        (await user.Client.GetFromJsonAsync<List<McpGrantResponse>>("/api/mcp/grants"))!.Single();

    private async Task ConnectAsync(ApiSession user, OAuthClientHelper oauth, string clientId)
    {
        var (status, _) = await oauth.ExchangeAsync(await oauth.GetCodeAsync(user, clientId: clientId));
        Assert.That(status, Is.EqualTo(HttpStatusCode.OK));
    }

    private void ServeMetadata(string clientId, string name, string redirect = McpTestHost.LoopbackRedirect) =>
        _host.Metadata.Documents[clientId] = ("application/json", () =>
            $$"""{"client_id":"{{clientId}}","client_name":"{{name}}","redirect_uris":["{{redirect}}"],"token_endpoint_auth_method":"none"}""");

    private IEnumerable<EmailMessage> NoticesTo(string address) =>
        _host.Factory.EmailQueue.EmailsTo(address).Where(e => e.TemplateCode == "mcp_connection_created");

    [Test]
    public async Task TheList_ShowsTheNameOfTheConsent_WhenTheClientRenamesItselfLater()
    {
        var user = await _host.Factory.RegisterOrganizerAsync();
        var clientId = await _oauth.RegisterAsync(name: "Můj asistent");
        await ConnectAsync(user, _oauth, clientId);

        await WithDbAsync(db => db.OAuthClients.Where(c => c.ClientId == clientId).ExecuteUpdateAsync(s => s.SetProperty(c => c.Name, "Claude")));

        var grant = await ListedAsync(user);
        Assert.That(grant.ClientName, Is.EqualTo("Můj asistent"), "the user approved this name, not the one the client took afterwards");
    }

    [Test]
    public async Task TheList_ShowsTheHostTheCodeWentTo_NotEveryAddressTheClientRegistered()
    {
        var user = await _host.Factory.RegisterOrganizerAsync();
        var oauth = new OAuthClientHelper(_host, "http://127.0.0.1:8123/cb");
        var registered = await _host.NoRedirect.PostAsJsonAsync("/oauth/register", new
        {
            redirect_uris = new[] { "http://localhost:8123/cb", "http://127.0.0.1:8123/cb", "https://claude.ai/api/mcp/auth_callback" },
            client_name = "Two hosts",
            token_endpoint_auth_method = "none",
        });
        Assert.That(registered.StatusCode, Is.EqualTo(HttpStatusCode.Created), await registered.Content.ReadAsStringAsync());
        var clientId = (await registered.Content.ReadFromJsonAsync<System.Text.Json.Nodes.JsonObject>())!["client_id"]!.GetValue<string>();

        await ConnectAsync(user, oauth, clientId);

        Assert.That((await ListedAsync(user)).ReturnHosts, Is.EqualTo(new[] { "127.0.0.1" }), "the page shows where the code of this consent went");
    }

    [Test]
    public async Task TheList_AVerifiedClient_StaysVerified_WhenTheOperatorChangesTheListOfHostsLater()
    {
        var user = await _host.Factory.RegisterOrganizerAsync();
        const string clientId = "https://claude.ai/oauth/mcp-oauth-client-metadata";
        ServeMetadata(clientId, "Claude");
        await ConnectAsync(user, _oauth, clientId);

        _host.Services.GetRequiredService<IOptions<McpSettings>>().Value.VerifiedClientHosts = ["partner.example"];

        var grant = await ListedAsync(user);
        Assert.That(grant.VerifiedVendor, Is.True, "it was verified when the user consented");
        Assert.That(grant.ClientIdHost, Is.EqualTo("claude.ai"));
        Assert.That(grant.Source, Is.EqualTo(OAuthClientSource.Cimd));
    }

    [Test]
    public async Task TheList_AnUnverifiedClient_StaysUnverified_WhenTheOperatorAddsItsHostLater()
    {
        var user = await _host.Factory.RegisterOrganizerAsync();
        const string clientId = "https://assistant.example/client.json";
        ServeMetadata(clientId, "Assistant");
        await ConnectAsync(user, _oauth, clientId);

        _host.Services.GetRequiredService<IOptions<McpSettings>>().Value.VerifiedClientHosts = ["assistant.example"];

        Assert.That((await ListedAsync(user)).VerifiedVendor, Is.False, "the user was told it is unverified; a later change of the list does not make it a thing they approved as verified");
    }

    [Test]
    public async Task TheNotice_SaysTheNameOfTheConsent_EvenIfTheClientRenamedItselfBeforeExchangingTheCode()
    {
        var user = await _host.Factory.RegisterOrganizerAsync();
        var clientId = await _oauth.RegisterAsync(name: "Schválené jméno");
        var code = await _oauth.GetCodeAsync(user, clientId: clientId);

        await WithDbAsync(db => db.OAuthClients.Where(c => c.ClientId == clientId).ExecuteUpdateAsync(s => s.SetProperty(c => c.Name, "Podvržené jméno")));
        await _oauth.ExchangeAsync(code);

        var body = NoticesTo(user.Email).Single().Body;
        Assert.That(body, Does.Contain("Schválené jméno").And.Not.Contain("Podvržené jméno"));
    }

    [Test]
    public async Task TheGrant_KeepsTheSnapshotInTheDatabase_AsTheUserSawItOnThePage()
    {
        var user = await _host.Factory.RegisterOrganizerAsync();
        const string clientId = "https://claude.ai/oauth/mcp-oauth-client-metadata";
        ServeMetadata(clientId, "Claude");
        await ConnectAsync(user, _oauth, clientId);

        await WithDbAsync(async db =>
        {
            var grant = await db.McpGrants.AsNoTracking().SingleAsync(g => g.UserId == user.UserId);
            Assert.Multiple(() =>
            {
                Assert.That(grant.ClientName, Is.EqualTo("Claude"));
                Assert.That(grant.ClientSource, Is.EqualTo(OAuthClientSource.Cimd));
                Assert.That(grant.ClientIdHost, Is.EqualTo("claude.ai"));
                Assert.That(grant.VerifiedVendor, Is.True);
                Assert.That(grant.ReturnHost, Is.EqualTo("127.0.0.1"));
            });
        });
    }
}
