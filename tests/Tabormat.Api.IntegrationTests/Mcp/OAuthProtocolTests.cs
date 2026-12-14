using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.OAuth;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The OAuth 2.1 authorization server of the MCP server, checked at the protocol level (D-108): what the C# SDK client would hide is spoken by hand here,
/// and the effects are asserted (codes, tokens, the whole grant), not the wording of the error descriptions. The clock is driven by the test.
/// </summary>
[TestFixture]
public class OAuthProtocolTests
{
    private const string OfflineAccess = "offline_access";

    private McpTestHost _host = null!;
    private OAuthClientHelper _oauth = null!;
    private ApiSession _organizer = null!;
    private ApiSession _parent = null!;

    [SetUp]
    public async Task SetUp()
    {
        _host = new McpTestHost();
        _oauth = new OAuthClientHelper(_host);
        _organizer = await _host.Factory.RegisterOrganizerAsync();
        _parent = await _host.Factory.RegisterParentAsync();
    }

    [TearDown]
    public void TearDown() => _host.Dispose();

    private async Task<HttpStatusCode> McpStatusAsync(string token) =>
        (await RawMcp.PostAsync(_host.NoRedirect, token, RawMcp.Rpc("tools/list"))).Status;

    private async Task<T> WithDbAsync<T>(Func<TabormatDbContext, Task<T>> action)
    {
        await using var scope = _host.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<TabormatDbContext>());
    }

    private static string[] ScopesOf(JsonObject body) =>
        [.. body["scope"]!.GetValue<string>().Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(s => s != OfflineAccess)];

    // --- metadata -------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task Metadata_NamesTheSameIssuerEverywhere()
    {
        // Clients compare the issuer of the resource metadata, of the server metadata and of iss as strings (RFC 9207, RFC 8414 section 3.3).
        var resource = (await _host.NoRedirect.GetFromJsonAsync<JsonObject>("/.well-known/oauth-protected-resource/mcp"))!;
        var server = (await _host.NoRedirect.GetFromJsonAsync<JsonObject>("/.well-known/oauth-authorization-server"))!;
        var code = await _oauth.GetCodeAsync(_organizer);
        var (_, _) = await _oauth.ExchangeAsync(code);

        var authorizationServers = resource["authorization_servers"]!.AsArray().Select(node => node!.GetValue<string>()).ToArray();
        Assert.That(authorizationServers, Is.EqualTo(new[] { McpTestHost.Api }));
        Assert.That(server["issuer"]!.GetValue<string>(), Is.EqualTo(authorizationServers[0]));
        Assert.That(resource["resource"]!.GetValue<string>(), Is.EqualTo(McpTestHost.Resource));
        var iss = System.Web.HttpUtility.ParseQueryString((await OAuthClientHelper.RedirectOf(await OAuthClientHelper.ApproveAsync(
            _organizer, OAuthClientHelper.RequestIdOf(await _oauth.AuthorizeAsync(await _oauth.RegisterAsync(), OAuthClientHelper.NewVerifier()))))).Query)["iss"];
        Assert.That(iss, Is.EqualTo(server["issuer"]!.GetValue<string>()));
    }

    [Test]
    public async Task Metadata_AdvertisesTheCapabilitiesOfTheServer()
    {
        var server = (await _host.NoRedirect.GetFromJsonAsync<JsonObject>("/.well-known/oauth-authorization-server"))!;

        Assert.That(server["code_challenge_methods_supported"]!.AsArray().Select(n => n!.GetValue<string>()), Is.EqualTo(new[] { "S256" }));
        Assert.That(server["authorization_response_iss_parameter_supported"]!.GetValue<bool>(), Is.True);
        Assert.That(server["client_id_metadata_document_supported"]!.GetValue<bool>(), Is.True);
        Assert.That(server["token_endpoint_auth_methods_supported"]!.AsArray().Select(n => n!.GetValue<string>()), Is.EqualTo(new[] { "none" }));
        Assert.That(server["grant_types_supported"]!.AsArray().Select(n => n!.GetValue<string>()), Is.EqualTo(new[] { "authorization_code", "refresh_token" }));
        Assert.That(server["authorization_endpoint"]!.GetValue<string>(), Is.EqualTo(McpTestHost.Api + "/oauth/authorize"));
        Assert.That(server["token_endpoint"]!.GetValue<string>(), Is.EqualTo(McpTestHost.Api + "/oauth/token"));
        Assert.That(server["registration_endpoint"]!.GetValue<string>(), Is.EqualTo(McpTestHost.Api + "/oauth/register"));
        Assert.That(server["revocation_endpoint"]!.GetValue<string>(), Is.EqualTo(McpTestHost.Api + "/oauth/revoke"));
        Assert.That(server["scopes_supported"]!.AsArray().Select(n => n!.GetValue<string>()), Is.SupersetOf(new[] { "tabormat.read", "tabormat.write" }));
    }

    [Test]
    public async Task ProtectedResourceMetadata_IsServedOnBothPaths()
    {
        foreach (var path in new[] { "/.well-known/oauth-protected-resource/mcp", "/.well-known/oauth-protected-resource" })
        {
            var document = (await _host.NoRedirect.GetFromJsonAsync<JsonObject>(path))!;

            Assert.That(document["resource"]!.GetValue<string>(), Is.EqualTo(McpTestHost.Resource), path);
            Assert.That(document["scopes_supported"]!.AsArray().Select(n => n!.GetValue<string>()), Is.EqualTo(new[] { "tabormat.read", "tabormat.write" }), path);
            Assert.That(document["bearer_methods_supported"]!.AsArray().Select(n => n!.GetValue<string>()), Is.EqualTo(new[] { "header" }), path);
        }
    }

    // --- tokens ---------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task CodeExchange_ReturnsOpaqueTokensOfTheGrantedAccess()
    {
        var a = await _oauth.GetCodeAsync(_organizer, access: "read");

        var (status, body) = await _oauth.ExchangeAsync(a);

        Assert.That(status, Is.EqualTo(HttpStatusCode.OK), body.ToJsonString());
        var access = body["access_token"]!.GetValue<string>();
        var refresh = body["refresh_token"]!.GetValue<string>();
        Assert.That(access, Does.StartWith("tmat_").And.Not.Contain('.'), "opaque, not a JWT");
        Assert.That(refresh, Does.StartWith("tmatr_"));
        Assert.That(body["token_type"]!.GetValue<string>(), Is.EqualTo("Bearer"));
        Assert.That(body["expires_in"]!.GetValue<int>(), Is.EqualTo(3600));
        Assert.That(ScopesOf(body), Is.EqualTo(new[] { "tabormat.read" }));
        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await McpStatusAsync(refresh), Is.EqualTo(HttpStatusCode.Unauthorized), "a refresh token is not an access token");
        Assert.That(await McpStatusAsync(a.Code), Is.EqualTo(HttpStatusCode.Unauthorized), "a code is not an access token");
    }

    [Test]
    public async Task CodeExchange_IssuesARefreshTokenEvenWhenOfflineAccessWasNotRequested()
    {
        // Without a refresh token the user would have to connect again every hour.
        var a = await _oauth.GetCodeAsync(_organizer, access: "read", scope: "tabormat.read");

        var (status, body) = await _oauth.ExchangeAsync(a);

        Assert.That(status, Is.EqualTo(HttpStatusCode.OK), body.ToJsonString());
        Assert.That(body["refresh_token"], Is.Not.Null);
    }

    [Test]
    public async Task CodeExchange_AcceptsOfflineAccessInTheRequestedScope()
    {
        var a = await _oauth.GetCodeAsync(_organizer, access: "read", scope: $"tabormat.read {OfflineAccess}");

        var (status, body) = await _oauth.ExchangeAsync(a);

        Assert.That(status, Is.EqualTo(HttpStatusCode.OK), body.ToJsonString());
        Assert.That(ScopesOf(body), Is.EqualTo(new[] { "tabormat.read" }), "offline_access is accepted and dropped");
        Assert.That(body["refresh_token"]!.GetValue<string>(), Does.StartWith("tmatr_"), "and a refresh token is issued, as it is without the scope");
    }

    [Test]
    public async Task CodeExchange_WithoutAResourceParameter_IsAccepted()
    {
        var a = await _oauth.GetCodeAsync(_organizer);

        var (status, _) = await _oauth.ExchangeAsync(a, resource: null);

        Assert.That(status, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task CodeExchange_WrongVerifier_IsRefusedAndDoesNotBurnTheCode()
    {
        // Whoever holds a stolen code but not the verifier must not be able to cost the rightful client its code.
        var a = await _oauth.GetCodeAsync(_organizer);

        var (status, body) = await _oauth.ExchangeAsync(a, verifier: OAuthClientHelper.NewVerifier());
        var (retry, retryBody) = await _oauth.ExchangeAsync(a);

        Assert.That(status, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(OAuthClientHelper.ErrorOf(body), Is.EqualTo("invalid_grant"));
        Assert.That(retry, Is.EqualTo(HttpStatusCode.OK), retryBody.ToJsonString());
    }

    [Test]
    public async Task CodeReplay_IsRefusedAndRevokesTheTokensIssuedFromIt()
    {
        var a = await _oauth.GetCodeAsync(_organizer);
        var (_, first) = await _oauth.ExchangeAsync(a);
        var access = first["access_token"]!.GetValue<string>();
        var refresh = first["refresh_token"]!.GetValue<string>();
        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.OK));

        var (status, body) = await _oauth.ExchangeAsync(a);

        Assert.That(status, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(OAuthClientHelper.ErrorOf(body), Is.EqualTo("invalid_grant"));
        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.Unauthorized), "the first holder may have been a thief");
        Assert.That((await _oauth.RefreshAsync(refresh, a.ClientId)).Status, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task Code_ExpiresAfter60Seconds()
    {
        var a = await _oauth.GetCodeAsync(_organizer);
        _host.Time.Advance(TimeSpan.FromSeconds(61));

        var (status, body) = await _oauth.ExchangeAsync(a);

        Assert.That(status, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(OAuthClientHelper.ErrorOf(body), Is.EqualTo("invalid_grant"));
    }

    [Test]
    public async Task Code_IsBoundToItsRedirectUriClientAndResource()
    {
        var a = await _oauth.GetCodeAsync(_organizer);
        var otherRedirect = await _oauth.ExchangeAsync(a, redirect: "http://127.0.0.1:9999/other");

        var b = await _oauth.GetCodeAsync(_organizer);
        var otherClient = await _oauth.TokenAsync(("grant_type", "authorization_code"), ("code", b.Code), ("client_id", await _oauth.RegisterAsync()),
            ("redirect_uri", _oauth.RedirectUri), ("code_verifier", b.Verifier));
        var unknownClient = await _oauth.TokenAsync(("grant_type", "authorization_code"), ("code", b.Code), ("client_id", "dcr_nobody"),
            ("redirect_uri", _oauth.RedirectUri), ("code_verifier", b.Verifier));

        var c = await _oauth.GetCodeAsync(_organizer);
        var otherResource = await _oauth.ExchangeAsync(c, resource: "http://localhost:15269/other");

        Assert.That(otherRedirect.Status, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(OAuthClientHelper.ErrorOf(otherRedirect.Body), Is.EqualTo("invalid_grant"));
        Assert.That(otherClient.Status, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(OAuthClientHelper.ErrorOf(otherClient.Body), Is.EqualTo("invalid_grant"));
        Assert.That(OAuthClientHelper.ErrorOf(unknownClient.Body), Is.EqualTo("invalid_client"));
        Assert.That(OAuthClientHelper.ErrorOf(otherResource.Body), Is.EqualTo("invalid_target"));
        // None of these burned the code of its rightful client.
        Assert.That((await _oauth.ExchangeAsync(b)).Status, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await _oauth.ExchangeAsync(c)).Status, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task Refresh_RotatesAndReuseOfAnOldTokenRevokesTheWholeGrant()
    {
        var a = await _oauth.GetCodeAsync(_organizer);
        var (_, first) = await _oauth.ExchangeAsync(a);
        var refresh1 = first["refresh_token"]!.GetValue<string>();

        var (status, second) = await _oauth.RefreshAsync(refresh1, a.ClientId);
        Assert.That(status, Is.EqualTo(HttpStatusCode.OK), second.ToJsonString());
        var access2 = second["access_token"]!.GetValue<string>();
        var refresh2 = second["refresh_token"]!.GetValue<string>();
        Assert.That(refresh2, Is.Not.EqualTo(refresh1));
        Assert.That(ScopesOf(second), Is.EqualTo(new[] { "tabormat.read", "tabormat.write" }));
        Assert.That(await McpStatusAsync(access2), Is.EqualTo(HttpStatusCode.OK));

        var (reuse, body) = await _oauth.RefreshAsync(refresh1, a.ClientId);

        Assert.That(reuse, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(OAuthClientHelper.ErrorOf(body), Is.EqualTo("invalid_grant"));
        Assert.That(await McpStatusAsync(access2), Is.EqualTo(HttpStatusCode.Unauthorized), "the grant is revoked: the newest access token is dead");
        Assert.That((await _oauth.RefreshAsync(refresh2, a.ClientId)).Status, Is.EqualTo(HttpStatusCode.BadRequest), "and the newest refresh token");
    }

    [Test]
    public async Task Refresh_IsBoundToItsClient()
    {
        var a = await _oauth.GetCodeAsync(_organizer);
        var (_, first) = await _oauth.ExchangeAsync(a);
        var refresh = first["refresh_token"]!.GetValue<string>();

        var foreign = await _oauth.RefreshAsync(refresh, await _oauth.RegisterAsync());
        var unknown = await _oauth.RefreshAsync(refresh, "dcr_someone_else");

        Assert.That(foreign.Status, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(OAuthClientHelper.ErrorOf(foreign.Body), Is.EqualTo("invalid_grant"));
        Assert.That(OAuthClientHelper.ErrorOf(unknown.Body), Is.EqualTo("invalid_client"));
        Assert.That((await _oauth.RefreshAsync(refresh, a.ClientId)).Status, Is.EqualTo(HttpStatusCode.OK), "the rightful client is not affected");
    }

    [Test]
    public async Task AccessToken_Lives60Minutes_RefreshToken30Days()
    {
        var a = await _oauth.GetCodeAsync(_organizer);
        var (_, first) = await _oauth.ExchangeAsync(a);
        var access = first["access_token"]!.GetValue<string>();

        _host.Time.Advance(TimeSpan.FromMinutes(59));
        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.OK));
        _host.Time.Advance(TimeSpan.FromMinutes(2));
        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.Unauthorized));

        var (ok, second) = await _oauth.RefreshAsync(first["refresh_token"]!.GetValue<string>(), a.ClientId);
        Assert.That(ok, Is.EqualTo(HttpStatusCode.OK));
        _host.Time.Advance(TimeSpan.FromDays(29));
        var (still, third) = await _oauth.RefreshAsync(second["refresh_token"]!.GetValue<string>(), a.ClientId);
        Assert.That(still, Is.EqualTo(HttpStatusCode.OK), "a refresh token lives 30 days from its issue");
        _host.Time.Advance(TimeSpan.FromDays(31));
        Assert.That((await _oauth.RefreshAsync(third["refresh_token"]!.GetValue<string>(), a.ClientId)).Status, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task Revoke_KillsTheWholeGrantAndAlwaysAnswers200()
    {
        var a = await _oauth.GetCodeAsync(_organizer);
        var (_, first) = await _oauth.ExchangeAsync(a);
        var access = first["access_token"]!.GetValue<string>();
        var refresh = first["refresh_token"]!.GetValue<string>();

        var revoke = await _host.NoRedirect.PostAsync("/oauth/revoke", new FormUrlEncodedContent([new("token", refresh), new("client_id", a.ClientId)]));
        var unknown = await _host.NoRedirect.PostAsync("/oauth/revoke", new FormUrlEncodedContent([new("token", "nonsense"), new("client_id", a.ClientId)]));
        var empty = await _host.NoRedirect.PostAsync("/oauth/revoke", new FormUrlEncodedContent([new("token", "")]));

        Assert.That(revoke.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(unknown.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(empty.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(revoke.Headers.CacheControl?.NoStore, Is.True);
        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.Unauthorized), "revoking the refresh token ends the whole grant");
        Assert.That((await _oauth.RefreshAsync(refresh, a.ClientId)).Status, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task Revoke_ByAnotherClient_DoesNothing()
    {
        var a = await _oauth.GetCodeAsync(_organizer);
        var (_, tokens) = await _oauth.ExchangeAsync(a);
        var access = tokens["access_token"]!.GetValue<string>();

        var response = await _host.NoRedirect.PostAsync("/oauth/revoke",
            new FormUrlEncodedContent([new("token", access), new("client_id", await _oauth.RegisterAsync())]));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.OK), "a client names itself: it can only end its own grant");
    }

    [Test]
    public async Task TokenEndpoint_RejectsWhatIsNotAForm_Repeats_AndUnknownGrantTypes()
    {
        var json = await _host.NoRedirect.PostAsJsonAsync("/oauth/token", new { grant_type = "refresh_token" });
        var unknown = await _oauth.TokenAsync(("grant_type", "password"), ("username", "a"), ("password", "b"));
        var clientCredentials = await _oauth.TokenAsync(("grant_type", "client_credentials"));
        var repeated = await _host.NoRedirect.PostAsync("/oauth/token", new FormUrlEncodedContent(
            [new("grant_type", "refresh_token"), new("client_id", "a"), new("client_id", "b"), new("refresh_token", "x")]));
        var missing = await _oauth.TokenAsync(("grant_type", "authorization_code"));

        Assert.That(json.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(OAuthClientHelper.ErrorOf(unknown.Body), Is.EqualTo("unsupported_grant_type"));
        Assert.That(OAuthClientHelper.ErrorOf(clientCredentials.Body), Is.EqualTo("unsupported_grant_type"));
        Assert.That(repeated.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(OAuthClientHelper.ErrorOf((await repeated.Content.ReadFromJsonAsync<JsonObject>())!), Is.EqualTo("invalid_request"));
        Assert.That(OAuthClientHelper.ErrorOf(missing.Body), Is.EqualTo("invalid_request"));
    }

    [Test]
    public async Task TokenEndpoint_TooBigBody_IsRefused()
    {
        var response = await _host.NoRedirect.PostAsync("/oauth/token", new FormUrlEncodedContent(
            [new("grant_type", "authorization_code"), new("code", new string('a', 20_000))]));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    // --- the authorization endpoint -------------------------------------------------------------------------------------------

    [Test]
    public async Task Authorize_DoesNotRedirectForAnUnknownClientOrAnUnregisteredRedirectUri()
    {
        var clientId = await _oauth.RegisterAsync();

        var unknownClient = await _oauth.AuthorizeAsync("dcr_nope", OAuthClientHelper.NewVerifier());
        var badRedirect = await _oauth.AuthorizeAsync(clientId, OAuthClientHelper.NewVerifier(), redirectUri: "http://127.0.0.1:9/evil");
        var missingClient = await _host.NoRedirect.GetAsync("/oauth/authorize?response_type=code");
        var evilRedirect = await _oauth.AuthorizeAsync(clientId, OAuthClientHelper.NewVerifier(), redirectUri: "https://evil.example/cb");

        foreach (var response in new[] { unknownClient, badRedirect, missingClient, evilRedirect })
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(response.Headers.Location, Is.Null, "an open redirect would hand the user to a page the attacker chose");
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("text/html"));
            Assert.That(response.Headers.CacheControl?.NoStore, Is.True);
        }
    }

    [Test]
    public async Task Authorize_ErrorPage_EncodesWhatItShows()
    {
        // The client id of an unknown client is the only thing of the request that could reach the page; it is not echoed at all.
        var response = await _host.NoRedirect.GetAsync("/oauth/authorize?response_type=code&client_id=%3Cscript%3Ealert(1)%3C%2Fscript%3E");
        var text = await response.Content.ReadAsStringAsync();

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(text, Does.Not.Contain("<script>"));
    }

    [TestCase("plain_method")]
    [TestCase("no_pkce")]
    [TestCase("bad_resource")]
    [TestCase("bad_scope")]
    [TestCase("response_type_token")]
    [TestCase("repeated_parameter")]
    [TestCase("state_too_long")]
    [TestCase("short_challenge")]
    public async Task Authorize_ErrorsAreRedirectedWithIssAndState(string defect)
    {
        var clientId = await _oauth.RegisterAsync();
        var verifier = OAuthClientHelper.NewVerifier();
        var redirectParameter = Uri.EscapeDataString(_oauth.RedirectUri);
        var challenge = OAuthClientHelper.Challenge(verifier);
        var response = defect switch
        {
            "plain_method" => await _oauth.AuthorizeAsync(clientId, verifier, method: "plain"),
            "no_pkce" => await _host.NoRedirect.GetAsync($"/oauth/authorize?response_type=code&client_id={clientId}&redirect_uri={redirectParameter}&state=st1"),
            "bad_resource" => await _oauth.AuthorizeAsync(clientId, verifier, resource: "http://localhost:15269/other"),
            "bad_scope" => await _oauth.AuthorizeAsync(clientId, verifier, scope: "admin"),
            "response_type_token" => await _host.NoRedirect.GetAsync(
                $"/oauth/authorize?response_type=token&client_id={clientId}&redirect_uri={redirectParameter}&code_challenge={challenge}&code_challenge_method=S256&state=st1"),
            "repeated_parameter" => await _host.NoRedirect.GetAsync(
                $"/oauth/authorize?response_type=code&client_id={clientId}&redirect_uri={redirectParameter}&code_challenge={challenge}&code_challenge_method=S256&state=st1&scope=tabormat.read&scope=tabormat.write"),
            "state_too_long" => await _oauth.AuthorizeAsync(clientId, verifier, state: new string('s', 600)),
            _ => await _host.NoRedirect.GetAsync(
                $"/oauth/authorize?response_type=code&client_id={clientId}&redirect_uri={redirectParameter}&code_challenge=short&code_challenge_method=S256&state=st1"),
        };

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        var location = response.Headers.Location!;
        var query = System.Web.HttpUtility.ParseQueryString(location.Query);
        Assert.That(location.ToString(), Does.StartWith(_oauth.RedirectUri));
        Assert.That(query["error"], Does.StartWith("invalid_").Or.EqualTo("unsupported_response_type"));
        Assert.That(query["iss"], Is.EqualTo(McpTestHost.Api));
        Assert.That(query["code"], Is.Null);
        if (defect == "state_too_long")
        {
            Assert.That(query["state"], Is.Null, "a state that is too long is not echoed");
        }
        else
        {
            Assert.That(query["state"], Is.EqualTo("st1"));
        }
    }

    [Test]
    public async Task Authorize_WithoutAScope_AsksForTheReadAccess()
    {
        var clientId = await _oauth.RegisterAsync();
        var verifier = OAuthClientHelper.NewVerifier();
        var query = new Dictionary<string, string?>
        {
            ["response_type"] = "code", ["client_id"] = clientId, ["redirect_uri"] = _oauth.RedirectUri,
            ["code_challenge"] = OAuthClientHelper.Challenge(verifier), ["code_challenge_method"] = "S256",
        };
        var authorize = await _host.NoRedirect.GetAsync(QueryHelpers.AddQueryString("/oauth/authorize", query));
        var requestId = OAuthClientHelper.RequestIdOf(authorize);

        var request = (await _organizer.Client.GetFromJsonAsync<JsonObject>($"/api/oauth/requests/{requestId}"))!;

        Assert.That(request["requestedAccess"]!.GetValue<string>(), Is.EqualTo("Read"));
    }

    [TestCase("https://claude.ai/api/mcp/auth_callback", true)]
    [TestCase("https://chatgpt.com/connector_platform_oauth_redirect", true)]
    [TestCase("https://chatgpt.com/connector/oauth/abc123", true)]
    [TestCase("http://localhost:5173/callback", true)]
    [TestCase("http://127.0.0.1:33418/callback", true)]
    [TestCase("http://[::1]:8080/cb", true)]
    [TestCase("https://chatgpt.com/connector/oauth/", false)]
    [TestCase("https://chatgpt.com.evil.example/connector/oauth/x", false)]
    [TestCase("https://claude.ai/api/mcp/auth_callback/extra", false)]
    [TestCase("https://claude.ai/api/mcp/auth_callback?x=1", false)]
    [TestCase("https://claude.ai/api/mcp/auth_callback#frag", false)]
    [TestCase("https://evil.example/cb", false)]
    [TestCase("http://evil.example/cb", false)]
    [TestCase("http://localhost.evil.example/cb", false)]
    [TestCase("http://localhost@evil.example/cb", false)]
    [TestCase("javascript:alert(1)", false)]
    [TestCase("https://claude.ai\\@evil.example/api/mcp/auth_callback", false)]
    public async Task Register_EnforcesTheRedirectUriAllowlist(string redirectUri, bool allowed)
    {
        var response = await _host.NoRedirect.PostAsJsonAsync("/oauth/register", new { redirect_uris = new[] { redirectUri }, client_name = "x" });

        Assert.That(response.StatusCode, Is.EqualTo(allowed ? HttpStatusCode.Created : HttpStatusCode.BadRequest), redirectUri);
        if (!allowed)
        {
            Assert.That(OAuthClientHelper.ErrorOf((await response.Content.ReadFromJsonAsync<JsonObject>())!), Is.EqualTo("invalid_redirect_uri"));
        }
    }

    [Test]
    public async Task Register_AnswersAPublicClientWhateverMethodWasAsked()
    {
        // The C# SDK asks for client_secret_post; no secret exists, RFC 7591 3.2.1 lets the server answer with another value.
        var response = await _host.NoRedirect.PostAsJsonAsync("/oauth/register", new
        {
            redirect_uris = new[] { "https://claude.ai/api/mcp/auth_callback" },
            client_name = "Claude\u202e",
            client_uri = "https://claude.ai",
            token_endpoint_auth_method = "client_secret_post",
            grant_types = new[] { "authorization_code", "refresh_token" },
        });
        var body = (await response.Content.ReadFromJsonAsync<JsonObject>())!;

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That(body["token_endpoint_auth_method"]!.GetValue<string>(), Is.EqualTo("none"));
        Assert.That(body["client_secret"], Is.Null);
        Assert.That(body["client_id"]!.GetValue<string>(), Does.StartWith("dcr_"));
        Assert.That(body["client_name"]!.GetValue<string>(), Is.EqualTo("Claude"), "the name is cleaned");
        Assert.That(body["client_uri"]!.GetValue<string>(), Is.EqualTo("https://claude.ai"));
        Assert.That(body["redirect_uris"]!.AsArray().Select(n => n!.GetValue<string>()), Is.EqualTo(new[] { "https://claude.ai/api/mcp/auth_callback" }));
        Assert.That(body["grant_types"]!.AsArray().Select(n => n!.GetValue<string>()), Is.EqualTo(new[] { "authorization_code", "refresh_token" }));
    }

    [Test]
    public async Task Register_Malformed_IsRefused()
    {
        var notObject = await _host.NoRedirect.PostAsJsonAsync("/oauth/register", new[] { "x" });
        var noRedirects = await _host.NoRedirect.PostAsJsonAsync("/oauth/register", new { client_name = "x" });
        var tooMany = await _host.NoRedirect.PostAsJsonAsync("/oauth/register",
            new { redirect_uris = Enumerable.Range(1, 11).Select(i => $"http://localhost:{8000 + i}/cb") });
        var notJson = await _host.NoRedirect.PostAsync("/oauth/register", new StringContent("{ nope", System.Text.Encoding.UTF8, "application/json"));
        var wrongType = await _host.NoRedirect.PostAsync("/oauth/register", new StringContent("{}", System.Text.Encoding.UTF8, "text/plain"));
        var huge = await _host.NoRedirect.PostAsJsonAsync("/oauth/register",
            new { redirect_uris = new[] { _oauth.RedirectUri }, client_name = new string('x', 20_000) });

        foreach (var response in new[] { notObject, noRedirects, tooMany, notJson, wrongType, huge })
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        }
    }

    [Test]
    public async Task Register_LongName_IsCut()
    {
        var response = await _host.NoRedirect.PostAsJsonAsync("/oauth/register",
            new { redirect_uris = new[] { _oauth.RedirectUri }, client_name = new string('x', 2000) });
        var body = (await response.Content.ReadFromJsonAsync<JsonObject>())!;

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That(body["client_name"]!.GetValue<string>(), Has.Length.EqualTo(100));
    }

    // --- the consent -----------------------------------------------------------------------------------------------------------

    [Test]
    public async Task Approve_NeedsTheJwtOfAUser_IsSingleUse_AndCanOnlyNarrowTheAccess()
    {
        var clientId = await _oauth.RegisterAsync();
        var verifier = OAuthClientHelper.NewVerifier();
        var requestId = OAuthClientHelper.RequestIdOf(await _oauth.AuthorizeAsync(clientId, verifier, scope: "tabormat.read"));

        var anonymous = await _host.NoRedirect.PostAsJsonAsync($"/api/oauth/requests/{requestId}/approve", new { access = "read" });
        var ok = await OAuthClientHelper.ApproveAsync(_organizer, requestId, "write");
        var second = await OAuthClientHelper.ApproveAsync(_organizer, requestId, "read");

        Assert.That(anonymous.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(ok.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "single use");
        var code = System.Web.HttpUtility.ParseQueryString((await OAuthClientHelper.RedirectOf(ok)).Query)["code"]!;
        var (_, tokens) = await _oauth.ExchangeAsync(new OAuthClientHelper.Authorized(clientId, code, verifier));
        Assert.That(ScopesOf(tokens), Is.EqualTo(new[] { "tabormat.read" }), "write was not asked for, so it was not granted although the user chose it");
    }

    [Test]
    public async Task Approve_TheUserMayChooseLessThanTheClientAskedFor()
    {
        var a = await _oauth.GetCodeAsync(_organizer, access: "read", scope: "tabormat.read tabormat.write");

        var (_, tokens) = await _oauth.ExchangeAsync(a);

        Assert.That(ScopesOf(tokens), Is.EqualTo(new[] { "tabormat.read" }));
    }

    [Test]
    public async Task Approve_WithoutAnAccess_IsABadRequest()
    {
        var requestId = OAuthClientHelper.RequestIdOf(await _oauth.AuthorizeAsync(await _oauth.RegisterAsync(), OAuthClientHelper.NewVerifier()));

        var empty = await _organizer.Client.PostAsJsonAsync($"/api/oauth/requests/{requestId}/approve", new { });
        var invalid = await _organizer.Client.PostAsJsonAsync($"/api/oauth/requests/{requestId}/approve", new { access = "admin" });
        var accepted = await OAuthClientHelper.ApproveAsync(_organizer, requestId, "read");

        Assert.That(empty.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(invalid.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(accepted.StatusCode, Is.EqualTo(HttpStatusCode.OK), "a refused body did not spend the request");
    }

    [Test]
    public async Task Deny_RedirectsWithAccessDenied_AndSpendsTheRequest()
    {
        var clientId = await _oauth.RegisterAsync();
        var requestId = OAuthClientHelper.RequestIdOf(await _oauth.AuthorizeAsync(clientId, OAuthClientHelper.NewVerifier()));

        var denied = await OAuthClientHelper.DenyAsync(_organizer, requestId);
        var approvedAfter = await OAuthClientHelper.ApproveAsync(_organizer, requestId);

        var redirect = await OAuthClientHelper.RedirectOf(denied);
        var query = System.Web.HttpUtility.ParseQueryString(redirect.Query);
        Assert.That(redirect.ToString(), Does.StartWith(_oauth.RedirectUri));
        Assert.That(query["error"], Is.EqualTo("access_denied"));
        Assert.That(query["state"], Is.EqualTo("st1"));
        Assert.That(query["iss"], Is.EqualTo(McpTestHost.Api));
        Assert.That(query["code"], Is.Null);
        Assert.That(approvedAfter.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Request_ShowsWhatTheUserDecides()
    {
        var clientId = await _oauth.RegisterAsync(name: "Můj asistent");
        var requestId = OAuthClientHelper.RequestIdOf(await _oauth.AuthorizeAsync(clientId, OAuthClientHelper.NewVerifier()));

        var request = (await _parent.Client.GetFromJsonAsync<JsonObject>($"/api/oauth/requests/{requestId}"))!;

        Assert.That(request["clientName"]!.GetValue<string>(), Is.EqualTo("Můj asistent"));
        Assert.That(request["source"]!.GetValue<string>(), Is.EqualTo("Dcr"));
        Assert.That(request["redirectHost"]!.GetValue<string>(), Is.EqualTo("127.0.0.1"));
        Assert.That(request["requestedAccess"]!.GetValue<string>(), Is.EqualTo("Write"));
        Assert.That(request["userRole"]!.GetValue<string>(), Is.EqualTo("Parent"));
        Assert.That(request["expiresAt"], Is.Not.Null);
        Assert.That(request.ToJsonString(), Does.Not.Contain(requestId).And.Not.Contain("st1").And.Not.Contain("code_challenge"));
    }

    [Test]
    public async Task Request_NeedsAUser_AndIsNotFoundWhenUnknownMalformedOrDecided()
    {
        var requestId = OAuthClientHelper.RequestIdOf(await _oauth.AuthorizeAsync(await _oauth.RegisterAsync(), OAuthClientHelper.NewVerifier()));

        var anonymous = await _host.NoRedirect.GetAsync($"/api/oauth/requests/{requestId}");
        var unknown = await _organizer.Client.GetAsync($"/api/oauth/requests/{new string('a', 43)}");
        var malformed = await _organizer.Client.GetAsync("/api/oauth/requests/not-a-request-id");
        await OAuthClientHelper.DenyAsync(_organizer, requestId);
        var decided = await _organizer.Client.GetAsync($"/api/oauth/requests/{requestId}");

        Assert.That(anonymous.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(unknown.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(malformed.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(decided.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Request_Expires_After10Minutes()
    {
        var requestId = OAuthClientHelper.RequestIdOf(await _oauth.AuthorizeAsync(await _oauth.RegisterAsync(), OAuthClientHelper.NewVerifier()));

        _host.Time.Advance(TimeSpan.FromMinutes(9));
        Assert.That((await _organizer.Client.GetAsync($"/api/oauth/requests/{requestId}")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        _host.Time.Advance(TimeSpan.FromMinutes(2));

        Assert.That((await _organizer.Client.GetAsync($"/api/oauth/requests/{requestId}")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That((await OAuthClientHelper.ApproveAsync(_organizer, requestId, "read")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Request_Id_IsOnlyStoredAsAHash_AndHas256BitsOfEntropy()
    {
        var requestId = OAuthClientHelper.RequestIdOf(await _oauth.AuthorizeAsync(await _oauth.RegisterAsync(), OAuthClientHelper.NewVerifier()));

        await using var scope = _host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        var hash = Tabormat.Application.Security.OAuthTokens.Hash(requestId);
        var stored = await db.OAuthAuthorizationRequests.AsNoTracking().SingleAsync(r => r.IdHash == hash);

        Assert.That(requestId, Has.Length.EqualTo(43));
        Assert.That(stored.IdHash, Is.EqualTo(hash).And.Not.EqualTo(requestId));
        Assert.That(stored.Id.ToString("N"), Is.Not.EqualTo(requestId), "the key of the row is not the secret either");
    }

    [Test]
    public async Task Request_AnotherSignedInUserHoldingTheId_DecidesAsThemselves()
    {
        // No cookie ties the SPA call to the browser that started the authorization: the 256-bit id is the only secret. Whoever holds it and is
        // signed in decides the request as themselves, and the grant is theirs (their role, their account). That is why the id is never logged.
        var clientId = await _oauth.RegisterAsync();
        var verifier = OAuthClientHelper.NewVerifier();
        var requestId = OAuthClientHelper.RequestIdOf(await _oauth.AuthorizeAsync(clientId, verifier));

        var approved = await OAuthClientHelper.ApproveAsync(_parent, requestId, "read");

        Assert.That(approved.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var code = System.Web.HttpUtility.ParseQueryString((await OAuthClientHelper.RedirectOf(approved)).Query)["code"]!;
        var (_, tokens) = await _oauth.ExchangeAsync(new OAuthClientHelper.Authorized(clientId, code, verifier));
        await using var scope = _host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        var grant = await db.McpGrants.AsNoTracking().SingleAsync(g => g.ClientId == clientId);
        Assert.That(grant.UserId, Is.EqualTo(_parent.UserId));
        Assert.That(grant.Role, Is.EqualTo(UserRole.Parent));
        Assert.That(tokens["access_token"], Is.Not.Null);
    }

    [Test]
    public async Task Approve_AMcpTokenIsNotACredentialOfTheApi_AndAnSpaJwtIsNotACredentialOfMcp()
    {
        var a = await _oauth.GetCodeAsync(_organizer);
        var (_, tokens) = await _oauth.ExchangeAsync(a);
        var access = tokens["access_token"]!.GetValue<string>();

        using var approve = new HttpRequestMessage(HttpMethod.Post, $"/api/oauth/requests/{new string('a', 43)}/approve") { Content = JsonContent.Create(new { access = "read" }) };
        approve.Headers.Authorization = new("Bearer", access);
        using var me = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        me.Headers.Authorization = new("Bearer", access);
        var spaJwt = _organizer.Client.DefaultRequestHeaders.Authorization!.Parameter!;

        Assert.That((await _host.NoRedirect.SendAsync(approve)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That((await _host.NoRedirect.SendAsync(me)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(await McpStatusAsync(spaJwt), Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task Reconsent_ReplacesTheOlderGrantOfTheSameUserAndClient_WhenTheNewCodeIsExchanged()
    {
        var clientId = await _oauth.RegisterAsync();
        var first = await _oauth.GetCodeAsync(_organizer, access: "read", clientId: clientId);
        var (_, firstTokens) = await _oauth.ExchangeAsync(first);
        var firstAccess = firstTokens["access_token"]!.GetValue<string>();
        Assert.That(await McpStatusAsync(firstAccess), Is.EqualTo(HttpStatusCode.OK));

        var second = await _oauth.GetCodeAsync(_organizer, access: "write", clientId: clientId);
        var (_, secondTokens) = await _oauth.ExchangeAsync(second);

        Assert.That(await McpStatusAsync(firstAccess), Is.EqualTo(HttpStatusCode.Unauthorized), "the older connection is replaced, not kept beside");
        Assert.That(await McpStatusAsync(secondTokens["access_token"]!.GetValue<string>()), Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await _oauth.RefreshAsync(firstTokens["refresh_token"]!.GetValue<string>(), clientId)).Status, Is.EqualTo(HttpStatusCode.BadRequest));
        var live = await WithDbAsync(db => db.McpGrants.AsNoTracking().Where(g => g.ClientId == clientId && g.UserId == _organizer.UserId && g.RevokedAt == null)
            .Select(g => g.Scopes).ToListAsync());
        Assert.That(live, Has.Count.EqualTo(1), "exactly one live connection of the user to this client");
        Assert.That(live[0], Does.Contain("tabormat.write"));
        Assert.That(await WithDbAsync(db => db.McpGrants.AsNoTracking().Where(g => g.ClientId == clientId && g.RevokedAt != null).Select(g => g.RevokedReason).SingleAsync()),
            Is.EqualTo("replaced"));
    }

    // --- boundaries, special characters and the edges of the parameters -------------------------------------------------------

    private const string NastyState = "a&iss=https://evil.example&code=x#y %";

    [Test]
    public async Task Code_IsGoodAt59Seconds_AndGoneAtSixty()
    {
        var early = await _oauth.GetCodeAsync(_organizer);
        _host.Time.Advance(TimeSpan.FromSeconds(59));
        Assert.That((await _oauth.ExchangeAsync(early)).Status, Is.EqualTo(HttpStatusCode.OK), "59 seconds after the consent");

        var late = await _oauth.GetCodeAsync(_organizer);
        _host.Time.Advance(TimeSpan.FromSeconds(60));
        var (status, body) = await _oauth.ExchangeAsync(late);

        Assert.That(status, Is.EqualTo(HttpStatusCode.BadRequest), "60 seconds after the consent");
        Assert.That(OAuthClientHelper.ErrorOf(body), Is.EqualTo("invalid_grant"));
    }

    [Test]
    public async Task TheState_ComesBackExactly_InApprovalDenialAndErrorRedirects_WithOneIssAndNoFragment()
    {
        var clientId = await _oauth.RegisterAsync();
        var approvedId = OAuthClientHelper.RequestIdOf(await _oauth.AuthorizeAsync(clientId, OAuthClientHelper.NewVerifier(), state: NastyState));
        var approved = await OAuthClientHelper.RedirectOf(await OAuthClientHelper.ApproveAsync(_organizer, approvedId));
        var deniedId = OAuthClientHelper.RequestIdOf(await _oauth.AuthorizeAsync(clientId, OAuthClientHelper.NewVerifier(), state: NastyState));
        var denied = await OAuthClientHelper.RedirectOf(await OAuthClientHelper.DenyAsync(_organizer, deniedId));
        var errored = (await _oauth.AuthorizeAsync(clientId, OAuthClientHelper.NewVerifier(), scope: "no-such-scope", state: NastyState)).Headers.Location!;

        foreach (var (name, redirect) in new[] { ("approval", approved), ("denial", denied), ("error", errored) })
        {
            var query = System.Web.HttpUtility.ParseQueryString(redirect.Query);
            Assert.That(redirect.ToString(), Does.StartWith(_oauth.RedirectUri), name);
            Assert.That(query["state"], Is.EqualTo(NastyState), $"{name}: the state is returned as it was sent, the characters of the query in it included");
            Assert.That(query.GetValues("iss"), Is.EqualTo(new[] { McpTestHost.Api }), $"{name}: one iss, the one of the server, whatever the state says");
            Assert.That(redirect.Fragment, Is.Empty, $"{name}: nothing of the state became a fragment");
        }

        Assert.That(System.Web.HttpUtility.ParseQueryString(approved.Query).GetValues("code"), Has.Length.EqualTo(1).And.All.StartWith("tmatc_"), "one code, the real one");
        Assert.That(System.Web.HttpUtility.ParseQueryString(denied.Query)["error"], Is.EqualTo("access_denied"));
        Assert.That(System.Web.HttpUtility.ParseQueryString(denied.Query)["code"], Is.Null);
        Assert.That(System.Web.HttpUtility.ParseQueryString(errored.Query)["error"], Is.EqualTo("invalid_scope"));
        Assert.That(System.Web.HttpUtility.ParseQueryString(errored.Query)["code"], Is.Null);
    }

    [Test]
    public async Task Resource_WithOrWithoutAClosingSlash_IsOurs_AnythingElseIsNot()
    {
        var clientId = await _oauth.RegisterAsync();

        OAuthClientHelper.RequestIdOf(await _oauth.AuthorizeAsync(clientId, OAuthClientHelper.NewVerifier(), resource: McpTestHost.Resource + "/"));
        foreach (var other in new[] { McpTestHost.Resource + "/x", McpTestHost.Resource + "//", McpTestHost.Api, McpTestHost.Resource.ToUpperInvariant(), "https://evil.example/mcp" })
        {
            var response = await _oauth.AuthorizeAsync(clientId, OAuthClientHelper.NewVerifier(), resource: other);
            Assert.That(System.Web.HttpUtility.ParseQueryString(response.Headers.Location!.Query)["error"], Is.EqualTo("invalid_target"), other);
        }

        var code = await _oauth.GetCodeAsync(_organizer);
        Assert.That((await _oauth.ExchangeAsync(code, resource: McpTestHost.Resource + "/")).Status, Is.EqualTo(HttpStatusCode.OK), "the exchange takes the slash form too");
    }

    [Test]
    public async Task Authorize_WithTwoResources_IsInvalidTarget()
    {
        var clientId = await _oauth.RegisterAsync();
        var resource = Uri.EscapeDataString(McpTestHost.Resource);
        var url = $"/oauth/authorize?response_type=code&client_id={clientId}&redirect_uri={Uri.EscapeDataString(_oauth.RedirectUri)}"
            + $"&code_challenge={OAuthClientHelper.Challenge(OAuthClientHelper.NewVerifier())}&code_challenge_method=S256&state=st1&resource={resource}&resource={resource}";

        var response = await _host.NoRedirect.GetAsync(url);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(System.Web.HttpUtility.ParseQueryString(response.Headers.Location!.Query)["error"], Is.EqualTo("invalid_target"), "a token for two resources is a token for neither");
    }

    [Test]
    public async Task Refresh_WithAnotherResource_IsInvalidTarget_AndTheTokenIsNotSpent()
    {
        var code = await _oauth.GetCodeAsync(_organizer);
        var (_, tokens) = await _oauth.ExchangeAsync(code);
        var refresh = tokens["refresh_token"]!.GetValue<string>();

        var (status, body) = await _oauth.TokenAsync(("grant_type", "refresh_token"), ("refresh_token", refresh), ("client_id", code.ClientId), ("resource", "https://evil.example/mcp"));

        Assert.That(status, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(OAuthClientHelper.ErrorOf(body), Is.EqualTo("invalid_target"));
        Assert.That((await _oauth.RefreshAsync(refresh, code.ClientId)).Status, Is.EqualTo(HttpStatusCode.OK), "a request that was refused for its resource spent nothing");
    }

    [Test]
    public async Task Revoke_WithTheAccessToken_EndsTheWholeGrant()
    {
        var code = await _oauth.GetCodeAsync(_organizer);
        var (_, tokens) = await _oauth.ExchangeAsync(code);
        var access = tokens["access_token"]!.GetValue<string>();

        var response = await _host.NoRedirect.PostAsync("/oauth/revoke",
            new FormUrlEncodedContent([new("token", access), new("client_id", code.ClientId)]));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That((await _oauth.RefreshAsync(tokens["refresh_token"]!.GetValue<string>(), code.ClientId)).Status, Is.EqualTo(HttpStatusCode.BadRequest),
            "the refresh token of the grant went with the access token");
        Assert.That(await WithDbAsync(db => db.McpGrants.AsNoTracking().Where(g => g.ClientId == code.ClientId).Select(g => g.RevokedReason).SingleAsync()), Is.EqualTo("client"));
    }

    [Test]
    public async Task Refresh_OfAGrantIdleFor30Days_IsRefused_EvenWhenTheTokenHasNotExpired()
    {
        var idle = await _oauth.GetCodeAsync(_organizer);
        var (_, idleTokens) = await _oauth.ExchangeAsync(idle);
        var almost = await _oauth.GetCodeAsync(_organizer);
        var (_, almostTokens) = await _oauth.ExchangeAsync(almost);
        var now = _host.Time.GetUtcNow().UtcDateTime;
        await WithDbAsync(db => db.McpGrants.Where(g => g.ClientId == idle.ClientId).ExecuteUpdateAsync(s => s.SetProperty(g => g.LastUsedAt, now.AddDays(-30))));
        await WithDbAsync(db => db.McpGrants.Where(g => g.ClientId == almost.ClientId).ExecuteUpdateAsync(s => s.SetProperty(g => g.LastUsedAt, now.AddDays(-30).AddMinutes(1))));

        Assert.That((await _oauth.RefreshAsync(idleTokens["refresh_token"]!.GetValue<string>(), idle.ClientId)).Status, Is.EqualTo(HttpStatusCode.BadRequest), "30 days of disuse");
        Assert.That((await _oauth.RefreshAsync(almostTokens["refresh_token"]!.GetValue<string>(), almost.ClientId)).Status, Is.EqualTo(HttpStatusCode.OK), "a minute short of it");
    }

    [Test]
    public async Task TheDatabase_HoldsOnlyHashes_OfTheRequestIdTheCodeAndTheTokens()
    {
        var clientId = await _oauth.RegisterAsync();
        var verifier = OAuthClientHelper.NewVerifier();
        var requestId = OAuthClientHelper.RequestIdOf(await _oauth.AuthorizeAsync(clientId, verifier));
        var code = System.Web.HttpUtility.ParseQueryString((await OAuthClientHelper.RedirectOf(await OAuthClientHelper.ApproveAsync(_organizer, requestId))).Query)["code"]!;
        var (_, tokens) = await _oauth.ExchangeAsync(new OAuthClientHelper.Authorized(clientId, code, verifier));
        var (_, rotated) = await _oauth.RefreshAsync(tokens["refresh_token"]!.GetValue<string>(), clientId);
        var secrets = new[]
        {
            requestId, code, tokens["access_token"]!.GetValue<string>(), tokens["refresh_token"]!.GetValue<string>(),
            rotated["access_token"]!.GetValue<string>(), rotated["refresh_token"]!.GetValue<string>(),
        };

        var tokenRows = await WithDbAsync(db => db.McpTokens.AsNoTracking().Where(t => t.Grant.ClientId == clientId).Select(t => t.TokenHash).ToListAsync());
        var requestRows = await WithDbAsync(db => db.OAuthAuthorizationRequests.AsNoTracking().Where(r => r.ClientId == clientId).Select(r => r.IdHash).ToListAsync());

        Assert.That(tokenRows, Has.Count.EqualTo(5), "the code, two access tokens and two refresh tokens");
        foreach (var secret in secrets.Skip(1))
        {
            Assert.That(tokenRows, Does.Contain(Tabormat.Application.Security.OAuthTokens.Hash(secret)), "the row of a token is its hash");
        }

        Assert.That(requestRows, Is.EqualTo(new[] { Tabormat.Application.Security.OAuthTokens.Hash(requestId) }));
        foreach (var secret in secrets)
        {
            var body = secret[(secret.IndexOf('_') + 1)..];
            Assert.That(tokenRows.Concat(requestRows).Where(row => row.Contains(body, StringComparison.Ordinal)), Is.Empty, "no stored value holds a secret, with its prefix or without");
        }
    }

    // --- client ID metadata documents (CIMD) ----------------------------------------------------------------------------------

    private static string Document(string id, string extra = "", string redirect = McpTestHost.LoopbackRedirect) =>
        $$"""{"client_id":"{{id}}","client_name":"CIMD client","redirect_uris":["{{redirect}}"],"token_endpoint_auth_method":"none"{{extra}}}""";

    private async Task<HttpStatusCode> AuthorizeWithMetadataAsync(string clientIdUrl)
    {
        var response = await _oauth.AuthorizeAsync(clientIdUrl, OAuthClientHelper.NewVerifier());
        return response.StatusCode;
    }

    [Test]
    public async Task Cimd_ValidDocument_IsAccepted_AndTheClientIsTheAddress()
    {
        var url = $"https://client-{Guid.NewGuid():N}.example/m.json";
        _host.Metadata.Documents[url] = ("application/json", () => Document(url));

        var authorize = await _oauth.AuthorizeAsync(url, OAuthClientHelper.NewVerifier());
        var requestId = OAuthClientHelper.RequestIdOf(authorize);
        var request = (await _organizer.Client.GetFromJsonAsync<JsonObject>($"/api/oauth/requests/{requestId}"))!;

        Assert.That(request["clientName"]!.GetValue<string>(), Is.EqualTo("CIMD client"));
        Assert.That(request["source"]!.GetValue<string>(), Is.EqualTo("Cimd"));
    }

    [Test]
    public async Task Cimd_UnacceptableAddresses_AreRefusedWithoutFetching()
    {
        var before = _host.Metadata.Requests.Count;
        foreach (var url in new[]
                 {
                     "http://client.example/m.json", "https://u:p@client.example/m.json", "https://client.example/", "https://client.example/m.json#x",
                     "https://client.example/a/../m.json", "https://client.example:8443/m.json", "https://10.1.2.3/m.json", "https://[::1]/m.json",
                     // One address in another spelling is another client_id: refused, not normalized (D-112).
                     "https://client.example./m.json", "https://Client.example/m.json", "https://client.example:443/m.json", "https://client.example/a/%2e%2e/m.json",
                     // The host of a client_id is ASCII: a lookalike of a vendor's host in another alphabet, or an international name not in punycode (D-118).
                     "https://cl\u0430ude.ai/oauth/client.json", "https://m\u00FCnchen.de/m.json",
                 })
        {
            Assert.That(await AuthorizeWithMetadataAsync(url), Is.EqualTo(HttpStatusCode.BadRequest), url);
        }

        Assert.That(_host.Metadata.Requests.Count, Is.EqualTo(before), "no request was made");
    }

    [Test]
    public async Task Cimd_BadDocuments_AreRefused()
    {
        var cases = new Dictionary<string, (string ContentType, Func<string> Body)>
        {
            ["wrong-id"] = ("application/json", () => Document("https://c.example/other.json")),
            ["html"] = ("text/html", () => Document("https://c.example/html")),
            ["secret"] = ("application/json", () => Document("https://c.example/secret", ",\"client_secret\":\"x\"")),
            ["auth-method"] = ("application/json", () => Document("https://c.example/auth-method").Replace("\"none\"", "\"client_secret_basic\"")),
            ["redirect"] = ("application/json", () => Document("https://c.example/redirect", redirect: "https://evil.example/cb")),
            ["huge"] = ("application/json", () => Document("https://c.example/huge", ",\"pad\":\"" + new string('x', 70_000) + "\"")),
            ["notjson"] = ("application/json", () => "<<<"),
        };
        foreach (var (name, (type, body)) in cases)
        {
            var url = $"https://c.example/{name}";
            _host.Metadata.Documents[url] = (type, body);
            Assert.That(await AuthorizeWithMetadataAsync(url), Is.EqualTo(HttpStatusCode.BadRequest), name);
        }

        Assert.That(await AuthorizeWithMetadataAsync("https://c.example/missing"), Is.EqualTo(HttpStatusCode.BadRequest), "a 404 is a refusal too");
    }

    [Test]
    public async Task Cimd_Document_IsCached24Hours_AndRefreshedAfterwards()
    {
        var url = $"https://client-{Guid.NewGuid():N}.example/cached.json";
        var name = "First name";
        _host.Metadata.Documents[url] = ("application/json", () => Document(url).Replace("CIMD client", name));
        await AuthorizeWithMetadataAsync(url);
        await AuthorizeWithMetadataAsync(url);
        Assert.That(_host.Metadata.Requests.Count(u => u.ToString() == url), Is.EqualTo(1), "the second authorization used the stored copy");

        _host.Time.Advance(TimeSpan.FromHours(23));
        name = "Second name";
        await AuthorizeWithMetadataAsync(url);
        Assert.That(_host.Metadata.Requests.Count(u => u.ToString() == url), Is.EqualTo(1), "23 hours after the download the copy is still the one that serves");

        _host.Time.Advance(TimeSpan.FromHours(1));
        var requestId = OAuthClientHelper.RequestIdOf(await _oauth.AuthorizeAsync(url, OAuthClientHelper.NewVerifier()));

        Assert.That(_host.Metadata.Requests.Count(u => u.ToString() == url), Is.EqualTo(2), "24 hours after it the document is downloaded again");
        var request = (await _organizer.Client.GetFromJsonAsync<JsonObject>($"/api/oauth/requests/{requestId}"))!;
        Assert.That(request["clientName"]!.GetValue<string>(), Is.EqualTo("Second name"));
    }

    [Test]
    public async Task Cimd_ARefreshWhoseAuthorizationWasAborted_IsStoredByTheNext_WithoutAnotherDownload()
    {
        // The new copy used to be stored only by the callers still waiting for the download: an authorization aborted meanwhile (a closed tab, a client
        // that gave up) left the old copy in the database, so the next authorization downloaded the document again, and so did every aborted one after it.
        var url = $"https://client-{Guid.NewGuid():N}.example/aborted.json";
        var name = "First name";
        _host.Metadata.Documents[url] = ("application/json", () => Document(url).Replace("CIMD client", name));
        await AuthorizeWithMetadataAsync(url);
        _host.Time.Advance(TimeSpan.FromHours(25));
        name = "Second name";

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _host.Metadata.Hold = () =>
        {
            started.TrySetResult();
            return release.Task;
        };
        var downloadedAt = _host.Time.GetUtcNow().UtcDateTime;
        await using (var scope = _host.Services.CreateAsyncScope())
        {
            using var aborted = new CancellationTokenSource();
            var find = scope.ServiceProvider.GetRequiredService<OAuthClientRegistry>().FindAsync(url, null, aborted.Token);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await aborted.CancelAsync();
            Assert.That(async () => await find, Throws.InstanceOf<OperationCanceledException>(), "the authorization was aborted during the download");
        }

        _host.Metadata.Hold = null;
        release.SetResult();
        var refreshes = _host.Services.GetRequiredService<ClientMetadataRefreshes>();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (refreshes.IsDownloading(url))
        {
            Assert.That(DateTime.UtcNow, Is.LessThan(deadline), "the download did not finish");
            await Task.Delay(10);
        }

        _host.Time.Advance(TimeSpan.FromMinutes(1));
        var requestId = OAuthClientHelper.RequestIdOf(await _oauth.AuthorizeAsync(url, OAuthClientHelper.NewVerifier()));

        Assert.That(_host.Metadata.Requests.Count(u => u.ToString() == url), Is.EqualTo(2), "the first download and the one refresh nobody waited for");
        var request = (await _organizer.Client.GetFromJsonAsync<JsonObject>($"/api/oauth/requests/{requestId}"))!;
        Assert.That(request["clientName"]!.GetValue<string>(), Is.EqualTo("Second name"), "the next authorization stored the refreshed copy");
        var fetchedAt = await WithDbAsync(db => db.OAuthClients.AsNoTracking().Where(c => c.ClientId == url).Select(c => c.MetadataFetchedAt).SingleAsync());
        Assert.That(fetchedAt, Is.EqualTo(downloadedAt).Within(TimeSpan.FromMilliseconds(1)), "with the time of the download, so the day of the cache starts then");

        _host.Time.Advance(TimeSpan.FromMinutes(5));
        await AuthorizeWithMetadataAsync(url);
        Assert.That(_host.Metadata.Requests.Count(u => u.ToString() == url), Is.EqualTo(2), "the stored copy serves from now on");
    }

    [Test]
    public async Task Cimd_WhenTheHostIsDown_TheOlderCopyServesForAWeekThenStops()
    {
        var url = $"https://client-{Guid.NewGuid():N}.example/outage.json";
        _host.Metadata.Documents[url] = ("application/json", () => Document(url));
        await AuthorizeWithMetadataAsync(url);

        _host.Metadata.Statuses[url] = HttpStatusCode.ServiceUnavailable;
        _host.Time.Advance(TimeSpan.FromDays(3));
        Assert.That(await AuthorizeWithMetadataAsync(url), Is.EqualTo(HttpStatusCode.Redirect), "a short outage of the client does not stop its users");
        _host.Time.Advance(TimeSpan.FromDays(5));

        Assert.That(await AuthorizeWithMetadataAsync(url), Is.EqualTo(HttpStatusCode.BadRequest), "a copy older than a week is not trusted");
    }

    [Test]
    public async Task Cimd_WhenTheHostIsDown_ItIsNotDownloadedOnEveryAuthorization()
    {
        var url = $"https://client-{Guid.NewGuid():N}.example/backoff.json";
        _host.Metadata.Documents[url] = ("application/json", () => Document(url));
        await AuthorizeWithMetadataAsync(url);
        _host.Metadata.Statuses[url] = HttpStatusCode.ServiceUnavailable;
        _host.Time.Advance(TimeSpan.FromDays(2));

        for (var i = 0; i < 3; i++)
        {
            Assert.That(await AuthorizeWithMetadataAsync(url), Is.EqualTo(HttpStatusCode.Redirect), "the older copy serves through the outage");
        }

        Assert.That(_host.Metadata.Requests.Count(u => u.ToString() == url), Is.EqualTo(2), "the first download and one refresh, then the backoff of the client");
        _host.Time.Advance(ClientMetadataRefreshes.Backoff);
        Assert.That(await AuthorizeWithMetadataAsync(url), Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(_host.Metadata.Requests.Count(u => u.ToString() == url), Is.EqualTo(3), "after the backoff the host is asked again");
    }

    [TestCase(HttpStatusCode.NotFound)]
    [TestCase(HttpStatusCode.Gone)]
    [TestCase(HttpStatusCode.Forbidden)]
    [TestCase(HttpStatusCode.Found)]
    public async Task Cimd_WhenTheHostSaysNo_TheOlderCopyDoesNotServe(HttpStatusCode status)
    {
        // An outage is waited out; a decision is not: the vendor that withdrew the document of a client must not find the stored copy still serving for a week.
        var url = $"https://client-{Guid.NewGuid():N}.example/{(int)status}.json";
        _host.Metadata.Documents[url] = ("application/json", () => Document(url));
        await AuthorizeWithMetadataAsync(url);

        _host.Metadata.Statuses[url] = status;
        _host.Time.Advance(TimeSpan.FromHours(25));

        Assert.That(await AuthorizeWithMetadataAsync(url), Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task Cimd_WhenTheDocumentNamesAnotherClient_TheOlderCopyDoesNotServe()
    {
        var url = $"https://client-{Guid.NewGuid():N}.example/renamed.json";
        _host.Metadata.Documents[url] = ("application/json", () => Document(url));
        await AuthorizeWithMetadataAsync(url);

        _host.Metadata.Documents[url] = ("application/json", () => Document("https://client-other.example/renamed.json"));
        _host.Time.Advance(TimeSpan.FromHours(25));

        Assert.That(await AuthorizeWithMetadataAsync(url), Is.EqualTo(HttpStatusCode.BadRequest), "a document that names another client is wrong, not unreachable");
    }

    // --- redirect addresses the operator configured (Mcp:RedirectUris, Mcp:RedirectUriPrefixes, Mcp:AllowLoopbackRedirects) --------------------

    private const string OwnCallback = "https://client.example/oauth/cb";

    /// <summary>A host whose allowlist is the client of its operator and nothing else: no callback of a vendor, no prefix, no loopback. It shares the database of the default host.</summary>
    private static McpTestHost OwnClientHost() => new(new Dictionary<string, string?>
    {
        ["Mcp:RedirectUris:0"] = OwnCallback,
        ["Mcp:RedirectUriPrefixes"] = "",
        ["Mcp:AllowLoopbackRedirects"] = "false",
    });

    private static async Task<string> ErrorOfAsync(HttpResponseMessage response) =>
        OAuthClientHelper.ErrorOf((await response.Content.ReadFromJsonAsync<JsonObject>())!);

    [Test]
    public async Task AConfiguredRedirectAddress_GoesThroughTheWholeFlow()
    {
        using var host = OwnClientHost();
        var oauth = new OAuthClientHelper(host, OwnCallback);
        var user = await host.Factory.RegisterParentAsync();

        // GetCodeAsync registers the client with the address, authorizes, approves and checks that the code, the state and iss come back to that address.
        var (status, body) = await oauth.ExchangeAsync(await oauth.GetCodeAsync(user, access: "read"));

        Assert.That(status, Is.EqualTo(HttpStatusCode.OK), body.ToJsonString());
        Assert.That((await RawMcp.PostAsync(host.NoRedirect, body["access_token"]!.GetValue<string>(), RawMcp.Rpc("tools/list"))).Status, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task AConfiguredRedirectAddress_DoesNotVouchForTheNameOfAVendor()
    {
        using var host = OwnClientHost();
        var oauth = new OAuthClientHelper(host, OwnCallback);
        var user = await host.Factory.RegisterParentAsync();
        var requestId = OAuthClientHelper.RequestIdOf(await oauth.AuthorizeAsync(await oauth.RegisterAsync(name: "Claude"), OAuthClientHelper.NewVerifier()));

        var request = (await user.Client.GetFromJsonAsync<JsonObject>($"/api/oauth/requests/{requestId}"))!;

        Assert.That(request["redirectHost"]!.GetValue<string>(), Is.EqualTo("client.example"), "the user sees where the code goes");
        Assert.That(request["unverifiedVendorName"]!.GetValue<bool>(), Is.True, "only the built-in callback of Claude vouches for a client named Claude (D-118)");
        Assert.That(request["namedVendor"]!.GetValue<string>(), Is.EqualTo("Claude"));
    }

    [Test]
    public async Task TheConfiguredList_IsTheWholeList()
    {
        using var host = OwnClientHost();
        var oauth = new OAuthClientHelper(host, OwnCallback);

        foreach (var refused in new[] { McpTestHost.LoopbackRedirect, "http://localhost:33418/callback", "https://claude.ai/api/mcp/auth_callback", "https://chatgpt.com/connector/oauth/abc", OwnCallback + "/" })
        {
            var response = await oauth.RegisterRawAsync(refused);

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), refused);
            Assert.That(await ErrorOfAsync(response), Is.EqualTo("invalid_redirect_uri"), refused);
        }
    }

    [Test]
    public async Task TheDefaultHost_RefusesAnAddressNobodyConfigured()
    {
        var response = await _oauth.RegisterRawAsync(OwnCallback);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await ErrorOfAsync(response), Is.EqualTo("invalid_redirect_uri"));
    }

    [Test]
    public async Task ACimdDocument_IsJudgedByTheConfiguredList()
    {
        using var host = OwnClientHost();
        var oauth = new OAuthClientHelper(host, OwnCallback);
        var loopback = $"https://client-{Guid.NewGuid():N}.example/loopback.json";
        var own = $"https://client-{Guid.NewGuid():N}.example/own.json";
        host.Metadata.Documents[loopback] = ("application/json", () => Document(loopback));
        host.Metadata.Documents[own] = ("application/json", () => Document(own, redirect: OwnCallback));

        var refused = await oauth.AuthorizeAsync(loopback, OAuthClientHelper.NewVerifier(), redirectUri: McpTestHost.LoopbackRedirect);
        var accepted = await oauth.AuthorizeAsync(own, OAuthClientHelper.NewVerifier());

        Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "a document that lists a loopback address, where loopback is off");
        Assert.That(refused.Headers.Location, Is.Null);
        Assert.That(accepted.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
    }

    [Test]
    public async Task AClientRegisteredBeforeTheListWasNarrowed_CannotAuthorizeAnyMore()
    {
        // One database: the client registered on the default host with a loopback address is known to the host where the operator has turned loopback off since.
        var clientId = await _oauth.RegisterAsync();
        using var narrowed = OwnClientHost();

        var response = await new OAuthClientHelper(narrowed).AuthorizeAsync(clientId, OAuthClientHelper.NewVerifier());

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(response.Headers.Location, Is.Null, "never a redirect to an address that is no longer allowed");
    }
}
