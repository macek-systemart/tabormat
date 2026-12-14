using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Infrastructure.OAuth;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>Serves client ID metadata documents from memory and counts the requests: stands in for the network, not for the validation (D-108).</summary>
public sealed class FakeMetadataHandler : HttpMessageHandler
{
    public Dictionary<string, (string ContentType, Func<string> Body)> Documents { get; } = [];

    /// <summary>An address that answers with this status and no document: a host that is down (503) or says no (410), whatever <see cref="Documents"/> holds.</summary>
    public Dictionary<string, HttpStatusCode> Statuses { get; } = [];

    public List<Uri> Requests { get; } = [];

    /// <summary>When set, every request waits for it before it is answered: a download the test holds in flight.</summary>
    public Func<Task>? Hold { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        lock (Requests)
        {
            Requests.Add(request.RequestUri!);
        }

        if (Hold is { } hold)
        {
            await hold();
        }

        if (Statuses.TryGetValue(request.RequestUri!.ToString(), out var status))
        {
            return new HttpResponseMessage(status);
        }

        return Documents.TryGetValue(request.RequestUri!.ToString(), out var document)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(document.Body(), Encoding.UTF8, document.ContentType) }
            : new HttpResponseMessage(HttpStatusCode.NotFound);
    }
}

/// <summary>
/// The API of the real pipeline with a clock the test drives (<see cref="Time"/>) and metadata documents from memory (<see cref="Metadata"/>). The issuer
/// is <see cref="Api"/> (<c>PublicUrls:Api</c> of <see cref="TabormatApiFactory"/>), the consent page of the SPA is <see cref="ConsentPage"/>.
/// </summary>
public sealed class McpTestHost : IDisposable
{
    public const string Api = "http://localhost:15269";
    public const string Resource = Api + "/mcp";
    public const string ConsentPage = "http://localhost:15081/pripojeni-ai#request=";
    public const string LoopbackRedirect = "http://127.0.0.1:8123/cb";

    // The write tools the tests register next to the real ones (TestWriteTools, TestThrowingWriteTools) are declared in this assembly: the input guard refuses a write tool the catalog does not know.
    static McpTestHost() => Tabormat.Api.Mcp.McpToolCatalog.Include(typeof(McpTestHost).Assembly);

    /// <summary>
    /// The tests of the protocol connect one user to dozens of clients, so the cap of live connections of a user is out of the way unless a test sets it
    /// (<c>Mcp:MaxGrantsPerUser</c>); the cap itself is tested with a small one.
    /// </summary>
    private static Dictionary<string, string?> WithTestDefaults(Dictionary<string, string?>? config)
    {
        var merged = new Dictionary<string, string?> { ["Mcp:MaxGrantsPerUser"] = "1000" };
        foreach (var (key, value) in config ?? [])
        {
            merged[key] = value;
        }

        return merged;
    }

    public McpTestHost(Dictionary<string, string?>? config = null, Action<IServiceCollection>? services = null)
    {
        Factory = new TabormatApiFactory(
            WithTestDefaults(config),
            s =>
            {
                s.Replace(ServiceDescriptor.Singleton(new ClientMetadataHttpClient(new HttpClient(Metadata))));
                services?.Invoke(s);
            },
            Time);
        NoRedirect = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    public FakeTimeProvider Time { get; } = new(DateTimeOffset.UtcNow);

    public FakeMetadataHandler Metadata { get; } = new();

    public TabormatApiFactory Factory { get; }

    /// <summary>An anonymous client that does not follow redirects (the browser of the user is simulated by the test).</summary>
    public HttpClient NoRedirect { get; }

    public IServiceProvider Services => Factory.Services;

    public void Dispose()
    {
        NoRedirect.Dispose();
        Factory.Dispose();
    }
}

/// <summary>The protocol of the OAuth sign-in spoken by hand (the SDK client hides most of what is checked here).</summary>
public sealed class OAuthClientHelper(McpTestHost host, string redirectUri = McpTestHost.LoopbackRedirect)
{
    public const string ReadScope = "tabormat.read";
    public const string WriteScope = "tabormat.write";

    public string RedirectUri { get; } = redirectUri;

    public string DefaultScope => $"{ReadScope} {WriteScope}";

    public sealed record Authorized(string ClientId, string Code, string Verifier);

    public sealed record Tokens(string Access, string Refresh, string Scope);

    public static string NewVerifier() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(48));

    public static string Challenge(string verifier) => WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    /// <summary>A request from the given client address (<paramref name="ip"/>, which the host takes for the remote address), or from none.</summary>
    private static HttpRequestMessage From(HttpMethod method, string uri, string? ip, HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, uri) { Content = content };
        if (ip is not null)
        {
            request.Headers.Add(TabormatApiFactory.ClientIpHeader, ip);
        }

        return request;
    }

    public Task<HttpResponseMessage> RegisterRawAsync(string? redirectUri = null, string name = "raw client", string? ip = null)
    {
        var body = JsonContent.Create(new { redirect_uris = new[] { redirectUri ?? RedirectUri }, client_name = name, token_endpoint_auth_method = "none" });
        return host.NoRedirect.SendAsync(From(HttpMethod.Post, "/oauth/register", ip, body));
    }

    public async Task<string> RegisterAsync(string? redirectUri = null, string name = "raw client", string? ip = null)
    {
        var response = await RegisterRawAsync(redirectUri, name, ip);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonObject>())!["client_id"]!.GetValue<string>();
    }

    public Task<HttpResponseMessage> AuthorizeAsync(string clientId, string verifier, string? scope = null, string? resource = McpTestHost.Resource,
        string? redirectUri = null, string method = "S256", string? state = "st1", string? ip = null)
    {
        var query = new Dictionary<string, string?>
        {
            ["response_type"] = "code",
            ["client_id"] = clientId,
            ["redirect_uri"] = redirectUri ?? RedirectUri,
            ["code_challenge"] = method == "S256" ? Challenge(verifier) : verifier,
            ["code_challenge_method"] = method,
            ["scope"] = scope ?? DefaultScope,
            ["state"] = state,
            ["resource"] = resource,
        };
        return host.NoRedirect.SendAsync(From(HttpMethod.Get, QueryHelpers.AddQueryString("/oauth/authorize", query), ip));
    }

    /// <summary>The id of the request from the redirect to the consent page of the SPA: it is in the fragment, which a browser never sends to a server (D-112).</summary>
    public static string RequestIdOf(HttpResponseMessage authorize)
    {
        Assert.That(authorize.StatusCode, Is.EqualTo(HttpStatusCode.Redirect), authorize.Content.ReadAsStringAsync().Result);
        var location = authorize.Headers.Location!.ToString();
        Assert.That(location, Does.StartWith(McpTestHost.ConsentPage));
        Assert.That(authorize.Headers.Location!.Query, Is.Empty, "the id is not in the query: a query is sent to the server that serves the page");
        return location[McpTestHost.ConsentPage.Length..];
    }

    /// <summary>Approves with the password of the user, as the page does: a recent sign-in does not look at it, an older one needs it (D-119).</summary>
    public static Task<HttpResponseMessage> ApproveAsync(ApiSession user, string requestId, string access = "write") =>
        user.Client.PostAsJsonAsync($"/api/oauth/requests/{requestId}/approve", new { access, password = user.Password });

    public static Task<HttpResponseMessage> DenyAsync(ApiSession user, string requestId) =>
        user.Client.PostAsync($"/api/oauth/requests/{requestId}/deny", null);

    public static async Task<Uri> RedirectOf(HttpResponseMessage approved)
    {
        Assert.That(approved.StatusCode, Is.EqualTo(HttpStatusCode.OK), await approved.Content.ReadAsStringAsync());
        return new Uri((await approved.Content.ReadFromJsonAsync<JsonObject>())!["redirectUrl"]!.GetValue<string>());
    }

    /// <summary>
    /// A code of a new authorization of <paramref name="user"/> for a client (registered here unless given) with the access the user chose. The clock of the
    /// test is moved on by a millisecond first (unless <paramref name="advanceClock"/> is false): two consents of a real user never carry the same instant, and
    /// which of two grants of the same instant is the newer is decided by their ids, which would make a test of "the newer replaces the older" a coin toss.
    /// </summary>
    public async Task<Authorized> GetCodeAsync(ApiSession user, string access = "write", string? scope = null, string? clientId = null, bool advanceClock = true)
    {
        if (advanceClock)
        {
            host.Time.Advance(TimeSpan.FromMilliseconds(1));
        }

        clientId ??= await RegisterAsync();
        var verifier = NewVerifier();
        var requestId = RequestIdOf(await AuthorizeAsync(clientId, verifier, scope));
        var redirect = await RedirectOf(await ApproveAsync(user, requestId, access));
        var query = System.Web.HttpUtility.ParseQueryString(redirect.Query);
        Assert.That(redirect.ToString(), Does.StartWith(RedirectUri));
        Assert.That(query["state"], Is.EqualTo("st1"));
        Assert.That(query["iss"], Is.EqualTo(McpTestHost.Api));
        return new Authorized(clientId, query["code"]!, verifier);
    }

    public async Task<(HttpStatusCode Status, JsonObject Body)> TokenAsync(params (string Key, string Value)[] form)
    {
        var response = await host.NoRedirect.PostAsync("/oauth/token", new FormUrlEncodedContent(form.Select(f => new KeyValuePair<string, string>(f.Key, f.Value))));
        Assert.That(response.Headers.CacheControl?.NoStore, Is.True, "Cache-Control: no-store");
        Assert.That(response.Headers.Pragma.ToString(), Is.EqualTo("no-cache"));
        return (response.StatusCode, (await response.Content.ReadFromJsonAsync<JsonObject>())!);
    }

    public Task<(HttpStatusCode Status, JsonObject Body)> ExchangeAsync(Authorized a, string? verifier = null, string? redirect = null, string? resource = McpTestHost.Resource)
    {
        var form = new List<(string, string)>
        {
            ("grant_type", "authorization_code"), ("code", a.Code), ("client_id", a.ClientId),
            ("redirect_uri", redirect ?? RedirectUri), ("code_verifier", verifier ?? a.Verifier),
        };
        if (resource is not null)
        {
            form.Add(("resource", resource));
        }

        return TokenAsync([.. form]);
    }

    public Task<(HttpStatusCode Status, JsonObject Body)> RefreshAsync(string refreshToken, string clientId) =>
        TokenAsync(("grant_type", "refresh_token"), ("refresh_token", refreshToken), ("client_id", clientId));

    public async Task<Tokens> ObtainTokensAsync(ApiSession user, string access = "write", string? clientName = null)
    {
        var clientId = clientName is null ? null : await RegisterAsync(name: clientName);
        var (status, body) = await ExchangeAsync(await GetCodeAsync(user, access, clientId: clientId));
        Assert.That(status, Is.EqualTo(HttpStatusCode.OK), body.ToJsonString());
        return new Tokens(body["access_token"]!.GetValue<string>(), body["refresh_token"]!.GetValue<string>(), body["scope"]!.GetValue<string>());
    }

    public static string ErrorOf(JsonObject body) => body["error"]!.GetValue<string>();
}

/// <summary>Raw JSON-RPC calls to <c>/mcp</c>.</summary>
public static class RawMcp
{
    public const string Protocol = "2025-11-25";

    public sealed record Reply(HttpStatusCode Status, HttpResponseMessage Message, string Body)
    {
        public string? Header(string name) => Message.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : null;

        /// <summary>The JSON-RPC payload: a plain JSON body, or the last <c>data:</c> line of an event stream.</summary>
        public JsonNode? Json()
        {
            var text = Body.TrimStart().StartsWith('{')
                ? Body
                : Body.Split('\n').Select(line => line.TrimEnd('\r')).LastOrDefault(line => line.StartsWith("data:", StringComparison.Ordinal))?[5..];
            return string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text);
        }
    }

    public static async Task<Reply> PostAsync(HttpClient http, string? bearer, object body, Action<HttpRequestMessage>? configure = null, string path = "/mcp")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        request.Headers.Add("MCP-Protocol-Version", Protocol);
        if (bearer is not null)
        {
            request.Headers.Authorization = new("Bearer", bearer);
        }

        configure?.Invoke(request);
        var response = await http.SendAsync(request);
        return new Reply(response.StatusCode, response, await response.Content.ReadAsStringAsync());
    }

    /// <summary>A POST with the body exactly as given (text, not a serialized object): for bodies that are not valid JSON-RPC.</summary>
    public static async Task<Reply> PostRawAsync(HttpClient http, string? bearer, string body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = new StringContent(body, new UTF8Encoding(false), "application/json") };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        request.Headers.Add("MCP-Protocol-Version", Protocol);
        if (bearer is not null)
        {
            request.Headers.Authorization = new("Bearer", bearer);
        }

        var response = await http.SendAsync(request);
        return new Reply(response.StatusCode, response, await response.Content.ReadAsStringAsync());
    }

    public static object Rpc(string method, object? @params = null, int id = 2) => new { jsonrpc = "2.0", id, method, @params = @params ?? new { } };

    public static object CallTool(string name, object? arguments = null, int id = 2) => Rpc("tools/call", new { name, arguments = arguments ?? new { } }, id);
}
