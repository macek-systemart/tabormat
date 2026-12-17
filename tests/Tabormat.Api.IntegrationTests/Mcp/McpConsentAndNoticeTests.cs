using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Serilog.Events;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// What the user is told about a connection (D-112): who is asking and whether Tabormat knows them (the consent request), the e-mail that follows a connection
/// that became live, the loopback port of a desktop client, the address of the consent page, and what the logs and the traces of all of it contain.
/// </summary>
[TestFixture]
public class McpConsentAndNoticeTests
{
    private const string ClaudeMetadata = "https://claude.ai/oauth/mcp-oauth-client-metadata";

    private static void ServeMetadata(McpTestHost host, string url, string name) =>
        host.Metadata.Documents[url] = ("application/json", () =>
            $$"""{"client_id":"{{url}}","client_name":"{{name}}","redirect_uris":["{{McpTestHost.LoopbackRedirect}}"],"token_endpoint_auth_method":"none"}""");

    private static async Task<JsonObject> ConsentOfAsync(McpTestHost host, ApiSession user, string clientId, string? ip = null, OAuthClientHelper? oauth = null)
    {
        oauth ??= new OAuthClientHelper(host);
        var requestId = OAuthClientHelper.RequestIdOf(await oauth.AuthorizeAsync(clientId, OAuthClientHelper.NewVerifier(), ip: ip));
        return (await user.Client.GetFromJsonAsync<JsonObject>($"/api/oauth/requests/{requestId}"))!;
    }

    // --- who is asking --------------------------------------------------------------------------------------------------------

    [Test]
    public async Task Consent_AClientAtAHostOfTheListOfVendors_IsVerified_AndTheHostIsShown()
    {
        using var host = new McpTestHost();
        var user = await host.Factory.RegisterOrganizerAsync();
        ServeMetadata(host, ClaudeMetadata, "Claude");

        var consent = await ConsentOfAsync(host, user, ClaudeMetadata);

        Assert.That(consent["verifiedVendor"]!.GetValue<bool>(), Is.True);
        Assert.That(consent["unverifiedVendorName"]!.GetValue<bool>(), Is.False, "a verified client is not the one posing as a vendor");
        Assert.That(consent["clientIdHost"]!.GetValue<string>(), Is.EqualTo("claude.ai"));
        Assert.That(consent["clientName"]!.GetValue<string>(), Is.EqualTo("Claude"));
        Assert.That(consent["userEmail"]!.GetValue<string>(), Is.EqualTo(user.Email), "the account the connection would be made to");
    }

    [Test]
    public async Task Consent_AClientThatBearsTheNameOfAVendorWithoutTheHost_IsUnverified_AndSaysSo()
    {
        using var host = new McpTestHost();
        var user = await host.Factory.RegisterOrganizerAsync();
        var lookAlike = "https://claude.ai.evil.example/oauth/client.json";
        ServeMetadata(host, lookAlike, "Claude (official)");

        var consent = await ConsentOfAsync(host, user, lookAlike);

        Assert.That(consent["verifiedVendor"]!.GetValue<bool>(), Is.False, "a host that only contains the name of a verified one is another host");
        Assert.That(consent["unverifiedVendorName"]!.GetValue<bool>(), Is.True);
        Assert.That(consent["clientIdHost"]!.GetValue<string>(), Is.EqualTo("claude.ai.evil.example"), "the user is shown where the name came from");
    }

    [Test]
    public async Task Consent_AClientThatRegisteredItself_IsNeverVerified_WhatEverItsNameOrItsHomePage()
    {
        using var host = new McpTestHost();
        var user = await host.Factory.RegisterOrganizerAsync();
        var oauth = new OAuthClientHelper(host);

        var posing = await ConsentOfAsync(host, user, await oauth.RegisterAsync(name: "Claude"));
        var plain = await ConsentOfAsync(host, user, await oauth.RegisterAsync(name: "My assistant"));

        Assert.That(posing["verifiedVendor"]!.GetValue<bool>(), Is.False);
        Assert.That(posing["unverifiedVendorName"]!.GetValue<bool>(), Is.True);
        Assert.That(posing["clientIdHost"], Is.Null, "there is no document, so no host to show");
        Assert.That(plain["verifiedVendor"]!.GetValue<bool>(), Is.False);
        Assert.That(plain["unverifiedVendorName"]!.GetValue<bool>(), Is.False, "an ordinary name is not a warning sign");
        Assert.That(plain["redirectHost"]!.GetValue<string>(), Is.EqualTo("127.0.0.1"));
    }

    // D-118: a client named after a vendor whose code goes to that vendor's own callback cannot use the code anywhere else, so it is only unverified.
    [TestCase("https://claude.ai/api/mcp/auth_callback", "Claude")]
    [TestCase("https://chatgpt.com/connector_platform_oauth_redirect", "ChatGPT")]
    [TestCase("https://chatgpt.com/connector/oauth/abc123", "OpenAI connector")]
    public async Task Consent_ARegisteredClientNamedAfterAVendor_WhoseCodeGoesToTheVendorsCallback_IsUnverified_ButNotPosing(string callback, string name)
    {
        using var host = new McpTestHost();
        var user = await host.Factory.RegisterOrganizerAsync();
        var oauth = new OAuthClientHelper(host, callback);
        var clientId = await oauth.RegisterAsync(name: name);

        var requestId = OAuthClientHelper.RequestIdOf(await oauth.AuthorizeAsync(clientId, OAuthClientHelper.NewVerifier()));
        var consent = (await user.Client.GetFromJsonAsync<JsonObject>($"/api/oauth/requests/{requestId}"))!;

        Assert.That(consent["verifiedVendor"]!.GetValue<bool>(), Is.False, "a client that registered itself is never verified");
        Assert.That(consent["unverifiedVendorName"]!.GetValue<bool>(), Is.False, "the code ends at the vendor either way");
        Assert.That(consent["redirectHost"]!.GetValue<string>(), Is.EqualTo(new Uri(callback).Host));
    }

    [Test]
    public async Task Consent_ARegisteredClientNamedAfterAVendor_WhoseCodeGoesToThisMachine_IsPosing()
    {
        using var host = new McpTestHost();
        var user = await host.Factory.RegisterOrganizerAsync();

        var consent = await ConsentOfAsync(host, user, await new OAuthClientHelper(host).RegisterAsync(name: "Claude"));

        Assert.That(consent["unverifiedVendorName"]!.GetValue<bool>(), Is.True, "a loopback address is where a stolen code would be used");
        Assert.That(consent["namedVendor"]!.GetValue<string>(), Is.EqualTo("Claude"));
        Assert.That(consent["redirectHost"]!.GetValue<string>(), Is.EqualTo("127.0.0.1"));
    }

    [Test]
    public async Task Consent_ANameWithALookalikeLetterOfAnotherAlphabet_IsPosing()
    {
        using var host = new McpTestHost();
        var user = await host.Factory.RegisterOrganizerAsync();
        var oauth = new OAuthClientHelper(host);

        var cyrillic = await ConsentOfAsync(host, user, await oauth.RegisterAsync(name: "Cl\u0430ude"));
        var greek = await ConsentOfAsync(host, user, await oauth.RegisterAsync(name: "\u039Fpen\u0391\u0399"));

        Assert.That(cyrillic["unverifiedVendorName"]!.GetValue<bool>(), Is.True, "Cl\u0430ude with a Cyrillic a is Claude to a person");
        Assert.That(greek["unverifiedVendorName"]!.GetValue<bool>(), Is.True);
        Assert.That(cyrillic["clientName"]!.GetValue<string>(), Is.EqualTo("Cl\u0430ude"), "the name is shown as it was sent; the warning is what tells it apart");
    }

    [Test]
    public async Task Consent_AMetadataClientAtAPunycodeHost_ShowsTheHostAsPunycode()
    {
        using var host = new McpTestHost();
        var user = await host.Factory.RegisterOrganizerAsync();
        var url = "https://xn--clude-5ve.ai/oauth/client.json";
        ServeMetadata(host, url, "Claude");

        var consent = await ConsentOfAsync(host, user, url);

        Assert.That(consent["clientIdHost"]!.GetValue<string>(), Is.EqualTo("xn--clude-5ve.ai"), "an international name is shown as xn--, never as the letters it imitates");
        Assert.That(consent["verifiedVendor"]!.GetValue<bool>(), Is.False);
        Assert.That(consent["unverifiedVendorName"]!.GetValue<bool>(), Is.True);
    }

    // D-118: a client named after one vendor whose code goes to the callback of another one is the pattern the warning is for.
    [TestCase("Claude", "https://chatgpt.com/connector_platform_oauth_redirect", "Claude")]
    [TestCase("ChatGPT", "https://claude.ai/api/mcp/auth_callback", "ChatGPT")]
    [TestCase("Anthropic assistant", "https://chatgpt.com/connector/oauth/abc123", "Claude")]
    public async Task Consent_ARegisteredClientNamedAfterAVendor_WhoseCodeGoesToTheCallbackOfAnotherVendor_IsPosing(string name, string callback, string namedVendor)
    {
        using var host = new McpTestHost();
        var user = await host.Factory.RegisterOrganizerAsync();
        var oauth = new OAuthClientHelper(host, callback);

        var consent = await ConsentOfAsync(host, user, await oauth.RegisterAsync(name: name), oauth: oauth);

        Assert.That(consent["unverifiedVendorName"]!.GetValue<bool>(), Is.True, "a name borrowed from one vendor, a code for another");
        Assert.That(consent["namedVendor"]!.GetValue<string>(), Is.EqualTo(namedVendor));
    }

    [Test]
    public async Task Consent_ANameOfTheService_IsPosing_EvenWithTheCallbackOfAVendor()
    {
        using var host = new McpTestHost();
        var user = await host.Factory.RegisterOrganizerAsync();
        var oauth = new OAuthClientHelper(host, "https://claude.ai/api/mcp/auth_callback");

        var consent = await ConsentOfAsync(host, user, await oauth.RegisterAsync(name: "T\u00E1bormat"), oauth: oauth);

        Assert.That(consent["unverifiedVendorName"]!.GetValue<bool>(), Is.True, "the service has no callback of its own to vouch for a client of that name");
        Assert.That(consent["namedVendor"]!.GetValue<string>(), Is.EqualTo("Tabormat"));
    }

    [Test]
    public async Task Consent_ANameThatIsNoVendor_HasNoNamedVendor()
    {
        using var host = new McpTestHost();
        var user = await host.Factory.RegisterOrganizerAsync();

        var consent = await ConsentOfAsync(host, user, await new OAuthClientHelper(host).RegisterAsync(name: "My assistant"));

        Assert.That(consent["unverifiedVendorName"]!.GetValue<bool>(), Is.False);
        Assert.That(consent["namedVendor"], Is.Null);
    }

    // A letter that draws as nothing is removed from the name when the client is stored, and would be dropped by the comparison in any case: either way
    // the page shows the name a person reads and warns about it.
    [TestCase("Cl\u3164aude", TestName = "HangulFiller")]
    [TestCase("Cl\uFFA0aude", TestName = "HalfwidthHangulFiller")]
    [TestCase("Cl\u115F\u1160aude", TestName = "HangulChoseongAndJungseongFillers")]
    [TestCase("C\u180B\uFE0Flaude", TestName = "VariationSelectors")]
    [TestCase("Cl\U000E0100\U000E0041aude", TestName = "SupplementaryVariationSelectorAndATag")]
    public async Task Consent_ANameWithCharactersThatDrawAsNothing_ShowsTheCleanName_AndIsPosing(string name)
    {
        using var host = new McpTestHost();
        var user = await host.Factory.RegisterOrganizerAsync();

        var consent = await ConsentOfAsync(host, user, await new OAuthClientHelper(host).RegisterAsync(name: name));

        Assert.That(consent["clientName"]!.GetValue<string>(), Is.EqualTo("Claude"), "nothing is left in the name that is not drawn");
        Assert.That(consent["unverifiedVendorName"]!.GetValue<bool>(), Is.True);
    }

    // Claude Code (version 2.1.80 and later) is known by a metadata document at claude.ai with two loopback addresses without a port; a server that
    // advertises metadata documents is told apart from one that does not by Claude Code itself, which then registers itself (older versions, other servers).
    // Against this server it is a verified client of the vendor, not the pattern the warning is for, and it may use any port of the loopback address.
    [TestCase("http://localhost:54321/callback", "localhost")]
    [TestCase("http://127.0.0.1:3118/callback", "127.0.0.1")]
    public async Task Consent_ClaudeCode_KnownByItsMetadataDocument_IsVerified_AndMayUseAnyLoopbackPort(string redirect, string host)
    {
        using var mcp = new McpTestHost();
        var user = await mcp.Factory.RegisterOrganizerAsync();
        var clientId = "https://claude.ai/oauth/claude-code-client-metadata";
        mcp.Metadata.Documents[clientId] = ("application/json", () =>
            $$"""{"client_id":"{{clientId}}","client_name":"Claude Code","client_uri":"https://claude.ai","redirect_uris":["http://localhost/callback","http://127.0.0.1/callback"],"grant_types":["authorization_code","refresh_token"],"response_types":["code"],"token_endpoint_auth_method":"none"}""");
        var oauth = new OAuthClientHelper(mcp);

        var requestId = OAuthClientHelper.RequestIdOf(await oauth.AuthorizeAsync(clientId, OAuthClientHelper.NewVerifier(), redirectUri: redirect));
        var consent = (await user.Client.GetFromJsonAsync<JsonObject>($"/api/oauth/requests/{requestId}"))!;

        Assert.That(consent["clientName"]!.GetValue<string>(), Is.EqualTo("Claude Code"));
        Assert.That(consent["verifiedVendor"]!.GetValue<bool>(), Is.True);
        Assert.That(consent["unverifiedVendorName"]!.GetValue<bool>(), Is.False, "a verified client is not the one posing as a vendor");
        Assert.That(consent["clientIdHost"]!.GetValue<string>(), Is.EqualTo("claude.ai"));
        Assert.That(consent["redirectHost"]!.GetValue<string>(), Is.EqualTo(host));
    }

    [Test]
    public async Task Consent_TheListOfVerifiedHosts_ReplacesTheDefaultOnes_WhenTheOperatorNamesHis()
    {
        using var host = new McpTestHost(new Dictionary<string, string?> { ["Mcp:VerifiedClientHosts:0"] = "partner.example" });
        var user = await host.Factory.RegisterOrganizerAsync();
        var partner = "https://partner.example/client.json";
        ServeMetadata(host, partner, "Partner assistant");
        ServeMetadata(host, ClaudeMetadata, "Claude");

        Assert.That((await ConsentOfAsync(host, user, partner))["verifiedVendor"]!.GetValue<bool>(), Is.True);
        Assert.That((await ConsentOfAsync(host, user, ClaudeMetadata))["verifiedVendor"]!.GetValue<bool>(), Is.False, "the list is the operator's, not the list plus the defaults");
    }

    // --- the e-mail about a new connection ------------------------------------------------------------------------------------

    private static IEnumerable<EmailMessage> NoticesTo(McpTestHost host, string address) =>
        host.Factory.EmailQueue.EmailsTo(address).Where(e => e.TemplateCode == "mcp_connection_created");

    [Test]
    public async Task Notice_IsSentWhenTheConnectionBecomesLive_NotAtTheConsent_AndNotAtARefresh()
    {
        using var host = new McpTestHost();
        var oauth = new OAuthClientHelper(host);
        var user = await host.Factory.RegisterOrganizerAsync();
        var clientId = await oauth.RegisterAsync(name: "Notice client");

        var code = await oauth.GetCodeAsync(user, clientId: clientId);
        Assert.That(NoticesTo(host, user.Email), Is.Empty, "a consent whose code never arrives has connected nothing");

        var (status, tokens) = await oauth.ExchangeAsync(code);
        Assert.That(status, Is.EqualTo(HttpStatusCode.OK));
        var notice = NoticesTo(host, user.Email).Single();
        Assert.That(notice.Subject, Is.Not.Empty);
        Assert.That(notice.Body, Does.Contain("Notice client").And.Contain("čtení a zápis").And.Contain("http://localhost:15081/ai-asistent"),
            "which application, what it may do, and where to disconnect it");
        Assert.That(AccountEmailHeader.Of(notice.Body), Is.EqualTo(await AccountEmailHeader.ExpectedAsync(host.Services)));
        Assert.That(notice.Headers!["Auto-Submitted"], Is.EqualTo("auto-generated"));
        foreach (var secret in new[] { code.Code, code.Verifier, tokens["access_token"]!.GetValue<string>(), tokens["refresh_token"]!.GetValue<string>() })
        {
            Assert.That(notice.Body, Does.Not.Contain(secret), "nothing that connects is in a mail");
        }

        await oauth.RefreshAsync(tokens["refresh_token"]!.GetValue<string>(), clientId);
        Assert.That((await oauth.ExchangeAsync(code)).Status, Is.EqualTo(HttpStatusCode.BadRequest), "a replayed code is refused");
        Assert.That(NoticesTo(host, user.Email).Count(), Is.EqualTo(1), "a refresh is not a new connection, and a refused exchange connects nothing");

        await oauth.ExchangeAsync(await oauth.GetCodeAsync(user));
        Assert.That(NoticesTo(host, user.Email).Count(), Is.EqualTo(2), "every new connection is told, the way the mail itself says");
    }

    [Test]
    public async Task Notice_ForAReadConnection_SaysReadOnly()
    {
        using var host = new McpTestHost();
        var oauth = new OAuthClientHelper(host);
        var user = await host.Factory.RegisterOrganizerAsync();

        await oauth.ExchangeAsync(await oauth.GetCodeAsync(user, "read"));

        var body = NoticesTo(host, user.Email).Single().Body;
        Assert.That(body, Does.Contain("s oprávněním <strong>čtení</strong>"));
    }

    // D-119: a user who did not connect the application can tell a stranger from a known one from the mail alone: who it is, where the code went, until when.
    [Test]
    public async Task Notice_SaysWhoTheApplicationIs_WhereTheCodeWent_AndUntilWhenTheConnectionLasts()
    {
        using var host = new McpTestHost();
        var user = await host.Factory.RegisterOrganizerAsync();
        var oauth = new OAuthClientHelper(host);
        ServeMetadata(host, ClaudeMetadata, "Claude");

        await oauth.ExchangeAsync(await oauth.GetCodeAsync(user, clientId: ClaudeMetadata));
        await oauth.ExchangeAsync(await oauth.GetCodeAsync(user, clientId: await oauth.RegisterAsync(name: "Claude")));
        var remote = new OAuthClientHelper(host, "https://claude.ai/api/mcp/auth_callback");
        await remote.ExchangeAsync(await remote.GetCodeAsync(user, clientId: await remote.RegisterAsync(name: "Claude (official)")));

        var end = Tabormat.Application.Services.PragueTime.ToPragueTime(host.Time.GetUtcNow().UtcDateTime.AddDays(180));
        var endText = $"{end.Day}. {end.Month}. {end.Year}";
        var bodies = NoticesTo(host, user.Email).Select(e => e.Body).ToList();
        Assert.That(bodies, Has.Count.EqualTo(3));
        Assert.That(bodies[0], Does.Contain("je <strong>ověřená</strong> a údaje o ní jsou z adresy claude.ai").And.Contain("se vrátila na <strong>tento počítač</strong>")
                .And.Contain($"Připojení platí do <strong>{endText}</strong>"),
            "a metadata document of a known vendor");
        Assert.That(bodies[1], Does.Contain("je <strong>neověřená</strong> a zaregistrovala se sama").And.Contain("se vrátila na <strong>tento počítač</strong>"),
            "the same name, but a client that registered itself is told apart");
        Assert.That(bodies[2], Does.Contain("je <strong>neověřená</strong> a zaregistrovala se sama").And.Contain("se vrátila na <strong>claude.ai</strong>"),
            "a code that went to a server is said to have gone there");
    }

    /// <summary>The queue of the tests until <see cref="Down"/> is set (a registration needs the mail with its code), then a queue that throws.</summary>
    private sealed class SwitchableQueue : IEmailQueueService
    {
        public IEmailQueueService? Inner { get; set; }

        public bool Down { get; set; }

        public Task<bool> PublishEmailAsync(EmailMessage message, CancellationToken cancellationToken = default) =>
            Down ? throw new InvalidOperationException("the queue is down") : Inner!.PublishEmailAsync(message, cancellationToken);
    }

    [Test]
    public async Task Notice_WhenTheQueueIsDown_TheTokensAreIssuedAnyway_AndTheFailureIsLogged()
    {
        var sink = new CapturingSink();
        var queue = new SwitchableQueue();
        using var host = new McpTestHost(services: services =>
        {
            McpHostExtensions.WithTestTools(sink)(services);
            services.Replace(ServiceDescriptor.Singleton<IEmailQueueService>(queue));
        });
        queue.Inner = host.Factory.EmailQueue;
        var oauth = new OAuthClientHelper(host);
        var user = await host.Factory.RegisterOrganizerAsync();
        queue.Down = true;

        var (status, tokens) = await oauth.ExchangeAsync(await oauth.GetCodeAsync(user));

        Assert.That(status, Is.EqualTo(HttpStatusCode.OK), tokens.ToJsonString());
        Assert.That((await RawMcp.PostAsync(host.NoRedirect, tokens["access_token"]!.GetValue<string>(), RawMcp.Rpc("tools/list"))).Status, Is.EqualTo(HttpStatusCode.OK),
            "the connection works: an application is not told it failed because a mail queue was down");
        Assert.That(sink.Events.Any(e => e.Level == LogEventLevel.Warning && e.Exception?.Message == "the queue is down"), Is.True, "and the operator can see it happened");
    }

    // --- the redirect address of a desktop client -----------------------------------------------------------------------------

    [Test]
    public async Task Loopback_ADesktopClientMayUseAnyPort_AndTheCodeGoesToThePortItAsksFor()
    {
        using var host = new McpTestHost();
        var user = await host.Factory.RegisterOrganizerAsync();
        var registered = new OAuthClientHelper(host);
        var clientId = await registered.RegisterAsync();
        var onAnotherPort = new OAuthClientHelper(host, "http://127.0.0.1:45678/cb");

        var code = await onAnotherPort.GetCodeAsync(user, clientId: clientId);
        var wrongPort = await onAnotherPort.GetCodeAsync(user, clientId: clientId);
        Assert.That(code.Code, Is.Not.EqualTo(wrongPort.Code));

        Assert.That((await registered.ExchangeAsync(wrongPort)).Status, Is.EqualTo(HttpStatusCode.BadRequest), "the code is bound to the address it was sent to");
        Assert.That((await onAnotherPort.ExchangeAsync(code)).Status, Is.EqualTo(HttpStatusCode.OK));
    }

    [TestCase("http://localhost:45678/cb", TestName = "AnotherLoopbackName")]
    [TestCase("http://127.0.0.1:45678/other", TestName = "AnotherPath")]
    [TestCase("http://127.0.0.2:45678/cb", TestName = "AnotherLoopbackAddress")]
    [TestCase("https://127.0.0.1:45678/cb", TestName = "AnotherScheme")]
    public async Task Loopback_OnlyThePortMayDiffer(string redirect)
    {
        using var host = new McpTestHost();
        var oauth = new OAuthClientHelper(host);
        var clientId = await oauth.RegisterAsync();

        var response = await oauth.AuthorizeAsync(clientId, OAuthClientHelper.NewVerifier(), redirectUri: redirect);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "an error page, never a redirect to an address the client did not register");
    }

    // --- the address of the consent page --------------------------------------------------------------------------------------

    [Test]
    public async Task Authorize_PutsTheIdOfTheRequestInTheFragment_WhichNoBrowserSendsToAServer()
    {
        using var host = new McpTestHost();
        var oauth = new OAuthClientHelper(host);

        var response = await oauth.AuthorizeAsync(await oauth.RegisterAsync(), OAuthClientHelper.NewVerifier());

        var location = response.Headers.Location!;
        Assert.That(location.GetLeftPart(UriPartial.Path), Is.EqualTo("http://localhost:15081/pripojeni-ai"));
        Assert.That(location.Query, Is.Empty);
        Assert.That(location.Fragment, Does.StartWith("#request=").And.Length.EqualTo("#request=".Length + 43), "a 256-bit id in the fragment");
    }

    // --- logs and traces ------------------------------------------------------------------------------------------------------

    [Test]
    public async Task TheLogsAtTheMostVerboseLevel_OfEveryPathOfTheSignIn_HoldNoSecretOfTheFlow()
    {
        // Two sources are kept back by the configuration of the application whatever the level elsewhere: the SDK (its Debug and Trace levels log the messages of
        // the protocol, with the arguments of the calls) and the invoker of controller actions (its Debug level logs the arguments of every action). Every other
        // source is asked for everything, which is what an operator who is chasing a problem does.
        var sink = new CapturingSink();
        var config = new Dictionary<string, string?> { ["Serilog:MinimumLevel:Default"] = "Verbose" };
        foreach (var source in new[] { "Microsoft", "Microsoft.AspNetCore", "Microsoft.EntityFrameworkCore", "System" })
        {
            config[$"Serilog:MinimumLevel:Override:{source}"] = "Verbose";
        }

        var queue = new SwitchableQueue();
        using var host = new McpTestHost(config, services: services =>
        {
            McpHostExtensions.WithTestTools(sink)(services);
            services.Replace(ServiceDescriptor.Singleton<IEmailQueueService>(queue));
        });
        queue.Inner = host.Factory.EmailQueue;
        var configuration = host.Services.GetRequiredService<IConfiguration>();
        Assert.That(configuration["Serilog:MinimumLevel:Override:ModelContextProtocol"], Is.EqualTo("Warning"),
            "the SDK is kept at Warning by the configuration of the application, which the test leaves as it is");
        Assert.That(configuration["Serilog:MinimumLevel:Override:Microsoft.AspNetCore.Mvc.Infrastructure.ControllerActionInvoker"], Is.EqualTo("Information"),
            "and so is the invoker of controller actions, whose Debug level logs the arguments of every action (the id of a consent request is one of them)");
        var oauth = new OAuthClientHelper(host);
        var user = await host.Factory.RegisterOrganizerAsync();
        queue.Down = true; // the notices of the connections below fail, which puts an exception into the log as well
        var secrets = new Dictionary<string, string>();

        var clientId = await oauth.RegisterAsync();
        var verifier = OAuthClientHelper.NewVerifier();
        var requestId = OAuthClientHelper.RequestIdOf(await oauth.AuthorizeAsync(clientId, verifier));
        secrets["request id"] = requestId;
        secrets["code verifier"] = verifier;
        Assert.That((await user.Client.GetAsync($"/api/oauth/requests/{requestId}")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var approved = await OAuthClientHelper.ApproveAsync(user, requestId);
        var code = System.Web.HttpUtility.ParseQueryString((await OAuthClientHelper.RedirectOf(approved)).Query)["code"]!;
        secrets["code"] = code;
        Assert.That((await oauth.ExchangeAsync(new OAuthClientHelper.Authorized(clientId, code, verifier), verifier: OAuthClientHelper.NewVerifier())).Status, Is.EqualTo(HttpStatusCode.BadRequest));
        var (_, tokens) = await oauth.ExchangeAsync(new OAuthClientHelper.Authorized(clientId, code, verifier));
        secrets["access token"] = tokens["access_token"]!.GetValue<string>();
        secrets["refresh token"] = tokens["refresh_token"]!.GetValue<string>();
        var (_, rotated) = await oauth.RefreshAsync(secrets["refresh token"], clientId);
        secrets["rotated access token"] = rotated["access_token"]!.GetValue<string>();
        secrets["rotated refresh token"] = rotated["refresh_token"]!.GetValue<string>();
        await oauth.RefreshAsync(secrets["refresh token"], clientId);

        var deniedRequest = OAuthClientHelper.RequestIdOf(await oauth.AuthorizeAsync(await oauth.RegisterAsync(), OAuthClientHelper.NewVerifier()));
        secrets["request id of a denied request"] = deniedRequest;
        Assert.That((await OAuthClientHelper.DenyAsync(user, deniedRequest)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var argument = $"ARGUMENT-{Guid.NewGuid():N}";
        var (_, fresh) = await oauth.ExchangeAsync(await oauth.GetCodeAsync(user));
        await RawMcp.PostAsync(host.NoRedirect, fresh["access_token"]!.GetValue<string>(), RawMcp.CallTool("get_current_user", new { note = argument }));
        secrets["arguments of a call"] = argument;
        secrets["a token somebody tried"] = "tmat_" + new string('c', 43);
        await RawMcp.PostAsync(host.NoRedirect, secrets["a token somebody tried"], RawMcp.Rpc("tools/list"));

        var texts = sink.Texts().ToList();
        Assert.That(sink.Events.Any(e => e.Level <= LogEventLevel.Debug), Is.True, "the host did log at the levels below Information: otherwise the test says nothing about them");
        Assert.That(texts.Any(t => t.Contains("/api/oauth/requests/{redacted}", StringComparison.Ordinal)), Is.True, "the consent calls are in the logs, with the id redacted");
        foreach (var (name, value) in secrets)
        {
            Assert.That(texts.Where(t => t.Contains(value, StringComparison.Ordinal)), Is.Empty, $"a log holds the {name}");
        }
    }

    [Test]
    public async Task TheTraceOfAConsentCall_NamesNoRequestId()
    {
        var paths = new ConcurrentQueue<string?>();
        var readSpanStopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var approveSpanStopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Microsoft.AspNetCore",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                var path = activity.GetTagItem("url.path") as string;
                paths.Enqueue(path);
                if (path == "/api/oauth/requests/{redacted}")
                {
                    readSpanStopped.TrySetResult();
                }
                else if (path == "/api/oauth/requests/{redacted}/approve")
                {
                    approveSpanStopped.TrySetResult();
                }
            },
        };
        ActivitySource.AddActivityListener(listener);
        using var host = new McpTestHost();
        var oauth = new OAuthClientHelper(host);
        var user = await host.Factory.RegisterOrganizerAsync();

        var requestId = OAuthClientHelper.RequestIdOf(await oauth.AuthorizeAsync(await oauth.RegisterAsync(), OAuthClientHelper.NewVerifier()));
        await user.Client.GetAsync($"/api/oauth/requests/{requestId}");
        await OAuthClientHelper.ApproveAsync(user, requestId);
        // The server stops the span of a request after the response has gone out, so the client can have the answer before the listener has the span (the gate
        // saw exactly that under load), and the span of the first call can stop after the one of the second; the test waits for both events, not for a time.
        var bothSpansStopped = Task.WhenAll(readSpanStopped.Task, approveSpanStopped.Task);
        Assert.That(await Task.WhenAny(bothSpansStopped, Task.Delay(TimeSpan.FromSeconds(30))), Is.SameAs(bothSpansStopped),
            "the spans of both calls stopped with the path redacted: a span without the tag would prove nothing");

        var seen = paths.ToList();
        Assert.That(seen, Does.Contain("/api/oauth/requests/{redacted}/approve"), "the span of the call carries the path, redacted: a span without the tag would prove nothing");
        Assert.That(seen, Does.Contain("/api/oauth/requests/{redacted}"));
        Assert.That(seen.Where(p => p is not null && p.Contains(requestId, StringComparison.Ordinal)), Is.Empty, "no span carries the id");
    }
}
