using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Authentication;
using SdkAuthorizationResult = ModelContextProtocol.Authentication.AuthorizationResult;
using ModelContextProtocol.Server;
using Serilog.Core;
using Serilog.Events;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.Mcp;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// A unique text for an argument of a tool that writes, which the guard of the texts (<see cref="McpOutboundTextGuard"/>) never refuses: the digits of a GUID become
/// letters. A plain GUID is no such text: now and then its hex holds an IBAN with a valid checksum glued in a word (<c>…de9832e3…</c>) or a run of digits that is a
/// birth number (<c>…3608274890…</c>), about one GUID in seven hundred, and the call is refused for that instead of doing what the test is about (the flaky
/// <c>McpAuditTests.ACallOverTheWriteBudget…</c> counted such a refusal as a second refusal of the budget).
/// </summary>
public static class McpTestText
{
    public static string Unique(string prefix) =>
        $"{prefix}-{new string(Guid.NewGuid().ToString("N").Select(c => c is >= '0' and <= '9' ? (char)('g' + (c - '0')) : c).ToArray())}";
}

/// <summary>
/// A tool that writes, for the tests only: the production server has no such tool yet (stage M1), but the scope guard, the write budget and the filtering of
/// the tool list have to be proven with something that is a write tool by the same rule the later tools follow (<see cref="McpPolicies.Write"/>).
/// </summary>
[McpServerToolType]
public sealed class TestWriteTools
{
    /// <summary>The texts the tool has been called with: proves that a refused call did not run.</summary>
    public static ConcurrentQueue<string> Calls { get; } = new();

    [McpServerTool(Name = "test_write", Title = "Test write", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [System.ComponentModel.Description("A tool of the tests that writes.")]
    [Authorize(Policy = McpPolicies.Write)]
    public static TestWriteResult TestWrite([System.ComponentModel.Description("Any text.")] string text)
    {
        Calls.Enqueue(text);
        return new TestWriteResult("done");
    }
}

/// <summary>
/// A tool of the tests with two policies (a scope and a role), the combination the later tools will carry: a write tool of organizers. A parent holding the
/// write scope must be refused by the role policy, and a refused call must neither run nor spend the write budget.
/// </summary>
[McpServerToolType]
public sealed class TestOrganizerWriteTools
{
    [McpServerTool(Name = "test_write_organizer", Title = "Test write (organizer)", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false,
        UseStructuredContent = true)]
    [System.ComponentModel.Description("A tool of the tests that writes and is for organizers only.")]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public static TestWriteResult TestWriteOrganizer([System.ComponentModel.Description("Any text.")] string text)
    {
        TestWriteTools.Calls.Enqueue(text);
        return new TestWriteResult("done");
    }
}

public sealed record TestWriteResult(string Status);

/// <summary>
/// A read tool of the tests that fails with an exception whose text is a secret (D-114): proves what the host does with an exception of a tool, which no production tool
/// is meant to throw but any of them could.
/// </summary>
[McpServerToolType]
public sealed class TestThrowingTools
{
    public const string Secret = "TAJNY-TEXT-VYJIMKY-4711";

    [McpServerTool(Name = "test_throw", Title = "Test throw", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [System.ComponentModel.Description("A tool of the tests that fails.")]
    [Authorize(Policy = McpPolicies.Read)]
    public static string TestThrow([System.ComponentModel.Description("Any id.")] Guid id) => throw new InvalidOperationException(Secret + " " + id);
}

/// <summary>Collects every log event of the host (registered as an <c>ILogEventSink</c>, which <c>ReadFrom.Services</c> of the API picks up).</summary>
public sealed class CapturingSink : ILogEventSink
{
    private readonly List<LogEvent> _events = [];

    public IReadOnlyList<LogEvent> Events
    {
        get
        {
            lock (_events)
            {
                return [.. _events];
            }
        }
    }

    public void Emit(LogEvent logEvent)
    {
        lock (_events)
        {
            _events.Add(logEvent);
        }
    }

    /// <summary>Everything an event says: the rendered message, every property value and the exception text.</summary>
    public IEnumerable<string> Texts() =>
        Events.Select(e => e.RenderMessage() + "\n" + string.Join("\n", e.Properties.Select(p => $"{p.Key}={p.Value}")) + "\n" + e.Exception);
}

/// <summary>One recorded HTTP exchange of the SDK client: what went over the wire.</summary>
public sealed record Exchange(HttpMethod Method, Uri Uri, HttpStatusCode Status, string? WwwAuthenticate, string? GrantType = null);

public sealed class RecordingHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    private readonly List<Exchange> _exchanges = [];

    public IReadOnlyList<Exchange> Exchanges
    {
        get
        {
            lock (_exchanges)
            {
                return [.. _exchanges];
            }
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // The grant of a call of the token endpoint (authorization_code or refresh_token), read from the form before it is sent: this is what tells a refresh
        // from the exchange of a code on the wire.
        string? grantType = null;
        if (request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath == "/oauth/token" && request.Content is not null)
        {
            grantType = System.Web.HttpUtility.ParseQueryString(await request.Content.ReadAsStringAsync(cancellationToken))["grant_type"];
        }

        var response = await base.SendAsync(request, cancellationToken);
        lock (_exchanges)
        {
            _exchanges.Add(new Exchange(request.Method, request.RequestUri!, response.StatusCode, response.Headers.WwwAuthenticate.ToString(), grantType));
        }

        return response;
    }
}

/// <summary>
/// The browser of the user and the page of the SPA, played for the SDK client: it opens the authorization address without following the redirect, reads the
/// request id from the redirect to the consent page, decides with the JWT of the user and hands the client what the redirect to the client would carry.
/// </summary>
public sealed class BrowserSimulator(McpTestHost host, ApiSession user)
{
    public List<Uri> AuthorizationUris { get; } = [];

    public List<string[]> RequestedScopes { get; } = [];

    /// <summary>The access the user gives, from the scopes the client asked for.</summary>
    public Func<string[], string> ChooseAccess { get; set; } = _ => "write";

    public Func<string, string>? TamperIssuer { get; set; }

    public bool Deny { get; set; }

    public async Task<SdkAuthorizationResult?> HandleAsync(AuthorizationCallbackContext context, CancellationToken cancellationToken)
    {
        AuthorizationUris.Add(context.AuthorizationUri);
        var query = System.Web.HttpUtility.ParseQueryString(context.AuthorizationUri.Query);
        var requested = (query["scope"] ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        RequestedScopes.Add(requested);

        var authorize = await host.NoRedirect.GetAsync(context.AuthorizationUri, cancellationToken);
        var requestId = OAuthClientHelper.RequestIdOf(authorize);

        var response = Deny
            ? await user.Client.PostAsync($"/api/oauth/requests/{requestId}/deny", null, cancellationToken)
            : await user.Client.PostAsJsonAsync($"/api/oauth/requests/{requestId}/approve", new { access = ChooseAccess(requested), password = user.Password }, cancellationToken);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync(cancellationToken));
        var redirectUrl = new Uri((await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken))!["redirectUrl"]!.GetValue<string>());

        Assert.That(redirectUrl.ToString(), Does.StartWith(context.RedirectUri.GetLeftPart(UriPartial.Path)));
        var result = System.Web.HttpUtility.ParseQueryString(redirectUrl.Query);
        if (result["error"] is not null)
        {
            return null;
        }

        var iss = result["iss"]!;
        return new SdkAuthorizationResult { Code = result["code"]!, State = result["state"], Iss = TamperIssuer?.Invoke(iss) ?? iss };
    }
}

public static class McpHostExtensions
{
    /// <summary>The services of a host of the MCP tests: the tool of the tests that writes and, when given, the sink of the log events.</summary>
    public static Action<IServiceCollection> WithTestTools(CapturingSink? sink = null) => services =>
    {
        services.AddMcpServer().WithTools<TestWriteTools>().WithTools<TestOrganizerWriteTools>();
        if (sink is not null)
        {
            services.AddSingleton<ILogEventSink>(sink);
        }
    };
}
