using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Tabormat.Application.Security;
using Tabormat.Infrastructure.OAuth;

namespace Tabormat.Tests.OAuth;

/// <summary>
/// The download and the checks of a client ID metadata document (CIMD, D-108): which addresses are acceptable at all, what a document must say, and
/// what the fetcher refuses (status, media type, size, a handler that fails). The connection itself is tested in <see cref="MetadataConnectGuardTests"/>.
/// </summary>
[TestFixture]
public class ClientMetadataFetcherTests
{
    private const string ClientId = "https://app.example.com/oauth/client.json";
    private const string ClaudeCallback = "https://claude.ai/api/mcp/auth_callback";

    private static string Doc(string? clientId = ClientId, string redirects = $"[\"{ClaudeCallback}\"]", string extra = "") =>
        $$"""{"client_id":{{(clientId is null ? "null" : $"\"{clientId}\"")}},"client_name":"Example","client_uri":"https://app.example.com","redirect_uris":{{redirects}}{{extra}}}""";

    // --- the address ---------------------------------------------------------------------------------------------------------

    [TestCase("https://app.example.com/oauth/client.json")]
    [TestCase("https://example.com/client")]
    [TestCase("https://example.com/a/b/c.json?v=2")]
    [TestCase("https://sub.domain.example.co.uk/x")]
    [TestCase("https://example.com/a%20b", TestName = "EncodedSpace")]
    // An international host is accepted only in its ASCII form, which is also what the consent page shows (D-118).
    [TestCase("https://xn--mnchen-3ya.de/client.json", TestName = "PunycodeHost")]
    public void IsAcceptableClientIdUrl_Acceptable_IsTrue(string url)
    {
        Assert.That(ClientMetadataFetcher.IsAcceptableClientIdUrl(url, out var uri), Is.True);
        Assert.That(uri.AbsoluteUri, Is.EqualTo(url), "an acceptable client_id is its own canonical form");
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("http://example.com/client.json", TestName = "Http")]
    [TestCase("https://example.com", TestName = "NoPath")]
    [TestCase("https://example.com/", TestName = "OnlySlash")]
    [TestCase("https://example.com:8443/client.json", TestName = "OtherPort")]
    [TestCase("https://user@example.com/client.json", TestName = "Userinfo")]
    [TestCase("https://user:pw@example.com/client.json", TestName = "UserinfoWithPassword")]
    [TestCase("https://example.com/client.json#frag", TestName = "Fragment")]
    [TestCase("https://example.com/a/../client.json", TestName = "DotDotSegment")]
    [TestCase("https://example.com/a/./client.json", TestName = "DotSegment")]
    [TestCase("https://example.com/../client.json", TestName = "LeadingDotDot")]
    [TestCase("https://example.com/a/..?x=1", TestName = "TrailingDotDotWithQuery")]
    [TestCase("https://127.0.0.1/client.json", TestName = "Ipv4Literal")]
    [TestCase("https://[::1]/client.json", TestName = "Ipv6Literal")]
    [TestCase("https://169.254.169.254/latest/meta-data", TestName = "CloudMetadataLiteral")]
    [TestCase("https://2130706433/client.json", TestName = "DecimalLiteral")]
    [TestCase("https://0x7f000001/client.json", TestName = "HexLiteral")]
    [TestCase("https://example.com/a b", TestName = "Space")]
    [TestCase("https://example.com/a\\b", TestName = "Backslash")]
    [TestCase("https://example.com/a\nb", TestName = "Newline")]
    [TestCase("https://example.com/\u00e9", TestName = "NonAscii")]
    // A host with a letter outside ASCII is refused, so a lookalike of a vendor's host never becomes a client (D-118): the host of a client_id must be ASCII,
    // an international name has to arrive as punycode (xn--), which the consent page then shows as it is.
    [TestCase("https://m\u00fcnchen.de/client.json", TestName = "NonAsciiHost")]
    [TestCase("https://cl\u0430ude.ai/oauth/client.json", TestName = "CyrillicLookalikeOfAVendorHost")]
    [TestCase("https://claude.\u0430i/oauth/client.json", TestName = "CyrillicLookalikeInTheTld")]
    [TestCase("https://\u0441hatgpt.com/client.json", TestName = "CyrillicEsInChatgptHost")]
    [TestCase("https://\uff43laude.ai/client.json", TestName = "FullwidthLetterInTheHost")]
    [TestCase("https://claude\u3002ai/client.json", TestName = "IdeographicFullStopInTheHost")]
    [TestCase("https://cl\u200baude.ai/client.json", TestName = "ZeroWidthSpaceInTheHost")]
    [TestCase("https://example.com/cl\u0430ude", TestName = "NonAsciiPathOnly")]
    // A client_id is its own canonical form: whatever the Uri class would change is one more spelling of an address, and is refused.
    [TestCase("https://example.com:443/client.json", TestName = "DefaultPortSpelledOut")]
    [TestCase("https://example.com/a/%2e%2e/client.json", TestName = "EncodedDotDot")]
    [TestCase("https://example.com/a/%2E%2E/client.json", TestName = "EncodedDotDotUpperCase")]
    [TestCase("https://Example.com/client.json", TestName = "UpperCaseHost")]
    [TestCase("HTTPS://example.com/client.json", TestName = "UpperCaseScheme")]
    [TestCase("https://example.com./client.json", TestName = "TrailingDotOfTheHost")]
    [TestCase("ftp://example.com/client.json", TestName = "Ftp")]
    [TestCase("file:///etc/passwd", TestName = "File")]
    [TestCase("//example.com/client.json", TestName = "SchemeRelative")]
    [TestCase("example.com/client.json", TestName = "NoScheme")]
    public void IsAcceptableClientIdUrl_Refused_IsFalse(string? url)
    {
        Assert.That(ClientMetadataFetcher.IsAcceptableClientIdUrl(url, out _), Is.False);
    }

    [Test]
    public void IsAcceptableClientIdUrl_TooLong_IsFalse()
    {
        Assert.That(ClientMetadataFetcher.IsAcceptableClientIdUrl("https://example.com/" + new string('a', 600), out _), Is.False);
    }

    // --- the document --------------------------------------------------------------------------------------------------------

    [Test]
    public void Parse_ValidDocument_ReturnsTheCheckedFields()
    {
        var metadata = ClientMetadataFetcher.Parse(ClientId, Encoding.UTF8.GetBytes(Doc(extra: ",\"token_endpoint_auth_method\":\"none\"")), OAuthRedirectUriPolicy.Default);

        Assert.That(metadata, Is.Not.Null);
        Assert.That(metadata!.ClientId, Is.EqualTo(ClientId));
        Assert.That(metadata.Name, Is.EqualTo("Example"));
        Assert.That(metadata.ClientUri, Is.EqualTo("https://app.example.com"));
        Assert.That(metadata.RedirectUris, Is.EqualTo(new[] { ClaudeCallback }));
    }

    [Test]
    public void Parse_NameAndHomePageAreCleaned()
    {
        var json = $$"""{"client_id":"{{ClientId}}","client_name":"Cla\u202eude","client_uri":"http://not-https.example.com","redirect_uris":["{{ClaudeCallback}}"]}""";

        var metadata = ClientMetadataFetcher.Parse(ClientId, Encoding.UTF8.GetBytes(json), OAuthRedirectUriPolicy.Default);

        Assert.That(metadata!.Name, Is.EqualTo("Claude"));
        Assert.That(metadata.ClientUri, Is.Null);
    }

    [Test]
    public void Parse_DuplicateRedirectUris_AreCollapsed()
    {
        var metadata = ClientMetadataFetcher.Parse(ClientId, Encoding.UTF8.GetBytes(Doc(redirects: $"[\"{ClaudeCallback}\",\"{ClaudeCallback}\"]")), OAuthRedirectUriPolicy.Default);

        Assert.That(metadata!.RedirectUris, Has.Length.EqualTo(1));
    }

    [Test]
    public void Parse_ClientIdOfAnotherDocument_IsRefused()
    {
        // The document must name itself: a document at one address cannot make another address a client.
        Assert.That(ClientMetadataFetcher.Parse(ClientId, Encoding.UTF8.GetBytes(Doc("https://other.example.com/oauth/client.json")), OAuthRedirectUriPolicy.Default), Is.Null);
        Assert.That(ClientMetadataFetcher.Parse(ClientId, Encoding.UTF8.GetBytes(Doc(ClientId + "/")), OAuthRedirectUriPolicy.Default), Is.Null);
        Assert.That(ClientMetadataFetcher.Parse(ClientId, Encoding.UTF8.GetBytes(Doc(clientId: null)), OAuthRedirectUriPolicy.Default), Is.Null);
    }

    [TestCase("[]")]
    [TestCase("[\"https://evil.example.com/callback\"]")]
    [TestCase("[\"https://claude.ai/api/mcp/auth_callback\",\"https://evil.example.com/callback\"]", TestName = "OneBadAmongGood")]
    [TestCase("[\"https://claude.ai/../api/mcp/auth_callback\"]")]
    [TestCase("[null]")]
    [TestCase("[1]")]
    [TestCase("\"https://claude.ai/api/mcp/auth_callback\"", TestName = "NotAnArray")]
    public void Parse_RedirectUrisOutsideTheAllowlist_AreRefused(string redirects)
    {
        Assert.That(ClientMetadataFetcher.Parse(ClientId, Encoding.UTF8.GetBytes(Doc(redirects: redirects)), OAuthRedirectUriPolicy.Default), Is.Null);
    }

    [Test]
    public void Parse_TheAllowlistIsTheOneOfThisInstance()
    {
        var policy = new OAuthRedirectUriPolicy(new Tabormat.Application.Settings.McpSettings { RedirectUris = ["https://client.example/cb"], AllowLoopbackRedirects = false });

        Assert.That(ClientMetadataFetcher.Parse(ClientId, Encoding.UTF8.GetBytes(Doc(redirects: "[\"https://client.example/cb\"]")), policy)!.RedirectUris,
            Is.EqualTo(new[] { "https://client.example/cb" }), "an address the operator configured");
        Assert.That(ClientMetadataFetcher.Parse(ClientId, Encoding.UTF8.GetBytes(Doc()), policy), Is.Null, "the callback of Claude is not on this list");
        Assert.That(ClientMetadataFetcher.Parse(ClientId, Encoding.UTF8.GetBytes(Doc(redirects: "[\"http://127.0.0.1:8123/cb\"]")), policy), Is.Null, "loopback is off");
    }

    [Test]
    public void Parse_TooManyRedirectUris_IsRefused()
    {
        var many = string.Join(",", Enumerable.Range(1, OAuthRedirectUriPolicy.MaxRedirectUris + 1).Select(i => $"\"http://localhost:{8000 + i}/cb\""));

        Assert.That(ClientMetadataFetcher.Parse(ClientId, Encoding.UTF8.GetBytes(Doc(redirects: $"[{many}]")), OAuthRedirectUriPolicy.Default), Is.Null);
    }

    [Test]
    public void Parse_NoRedirectUrisProperty_IsRefused()
    {
        var json = $$"""{"client_id":"{{ClientId}}","client_name":"Example"}""";

        Assert.That(ClientMetadataFetcher.Parse(ClientId, Encoding.UTF8.GetBytes(json), OAuthRedirectUriPolicy.Default), Is.Null);
    }

    [TestCase(",\"client_secret\":\"s3cret\"")]
    [TestCase(",\"jwks\":{\"keys\":[]}")]
    [TestCase(",\"jwks_uri\":\"https://app.example.com/jwks\"")]
    [TestCase(",\"token_endpoint_auth_method\":\"client_secret_basic\"")]
    [TestCase(",\"token_endpoint_auth_method\":\"private_key_jwt\"")]
    [TestCase(",\"token_endpoint_auth_method\":null")]
    [TestCase(",\"token_endpoint_auth_method\":1")]
    public void Parse_ClientThatAuthenticates_IsRefused(string extra)
    {
        Assert.That(ClientMetadataFetcher.Parse(ClientId, Encoding.UTF8.GetBytes(Doc(extra: extra)), OAuthRedirectUriPolicy.Default), Is.Null);
    }

    [TestCase("[]")]
    [TestCase("\"text\"")]
    [TestCase("1")]
    [TestCase("null")]
    public void Parse_NotAnObject_IsRefused(string json)
    {
        Assert.That(ClientMetadataFetcher.Parse(ClientId, Encoding.UTF8.GetBytes(json), OAuthRedirectUriPolicy.Default), Is.Null);
    }

    [Test]
    public void Parse_NotJson_Throws()
    {
        Assert.Catch<System.Text.Json.JsonException>(() => ClientMetadataFetcher.Parse(ClientId, "<html>"u8.ToArray(), OAuthRedirectUriPolicy.Default));
    }

    // --- the download --------------------------------------------------------------------------------------------------------

    [Test]
    public async Task Fetch_ValidDocument_ReturnsTheMetadata()
    {
        var fetcher = Fetcher(_ => Json(Doc()));

        var fetch = await fetcher.FetchAsync(ClientId, CancellationToken.None);

        Assert.That(fetch.Metadata, Is.Not.Null);
        Assert.That(fetch.Failure, Is.EqualTo(ClientMetadataFailure.None));
        Assert.That(fetch.Metadata!.RedirectUris, Is.EqualTo(new[] { ClaudeCallback }));
    }

    [Test]
    public async Task Fetch_SendsAJsonAcceptHeader_ToTheAddressOfTheClient_WithoutCredentials()
    {
        HttpRequestMessage? seen = null;
        var fetcher = Fetcher(request =>
        {
            seen = request;
            return Json(Doc());
        });

        await fetcher.FetchAsync(ClientId, CancellationToken.None);

        Assert.That(seen!.Method, Is.EqualTo(HttpMethod.Get));
        Assert.That(seen.RequestUri!.AbsoluteUri, Is.EqualTo(ClientId));
        Assert.That(seen.Headers.Accept.ToString(), Is.EqualTo("application/json"));
        Assert.That(seen.Headers.Authorization, Is.Null);
    }

    [Test]
    public async Task Fetch_UnacceptableAddress_NeverCallsTheNetwork()
    {
        var calls = 0;
        var fetcher = Fetcher(_ =>
        {
            calls++;
            return Json(Doc());
        });

        Assert.That((await fetcher.FetchAsync("http://app.example.com/oauth/client.json", CancellationToken.None)).Metadata, Is.Null);
        Assert.That((await fetcher.FetchAsync("https://127.0.0.1/client.json", CancellationToken.None)).Metadata, Is.Null);
        Assert.That(calls, Is.Zero);
    }

    // The host said no: a later try would get the same answer.
    [TestCase(HttpStatusCode.NotFound)]
    [TestCase(HttpStatusCode.Gone)]
    [TestCase(HttpStatusCode.Forbidden)]
    [TestCase(HttpStatusCode.Found)]
    [TestCase(HttpStatusCode.NoContent)]
    public async Task Fetch_StatusThatIsAnAnswer_IsRejected(HttpStatusCode status)
    {
        var fetcher = Fetcher(_ => new HttpResponseMessage(status) { Content = new StringContent(Doc(), Encoding.UTF8, "application/json") });

        var fetch = await fetcher.FetchAsync(ClientId, CancellationToken.None);

        Assert.That(fetch.Metadata, Is.Null);
        Assert.That(fetch.Failure, Is.EqualTo(ClientMetadataFailure.Rejected), "an older copy must not outlive an answer of no");
    }

    // The host is broken or busy: it may be well in a minute.
    [TestCase(HttpStatusCode.InternalServerError)]
    [TestCase(HttpStatusCode.BadGateway)]
    [TestCase(HttpStatusCode.ServiceUnavailable)]
    [TestCase(HttpStatusCode.GatewayTimeout)]
    [TestCase(HttpStatusCode.TooManyRequests)]
    public async Task Fetch_StatusOfAnOutage_IsUnavailable(HttpStatusCode status)
    {
        var fetcher = Fetcher(_ => new HttpResponseMessage(status) { Content = new StringContent(Doc(), Encoding.UTF8, "application/json") });

        var fetch = await fetcher.FetchAsync(ClientId, CancellationToken.None);

        Assert.That(fetch.Metadata, Is.Null);
        Assert.That(fetch.Failure, Is.EqualTo(ClientMetadataFailure.Unavailable));
    }

    [Test]
    public async Task Fetch_Success_HasNoFailure()
    {
        var fetch = await Fetcher(_ => Json(Doc())).FetchAsync(ClientId, CancellationToken.None);

        Assert.That(fetch.Failure, Is.EqualTo(ClientMetadataFailure.None));
        Assert.That(fetch.Metadata, Is.Not.Null);
    }

    [Test]
    public async Task Fetch_UnacceptableAddress_IsRejected()
    {
        Assert.That((await Fetcher(_ => Json(Doc())).FetchAsync("http://app.example.com/oauth/client.json", CancellationToken.None)).Failure, Is.EqualTo(ClientMetadataFailure.Rejected));
    }

    [Test]
    public async Task Fetch_DocumentThatNamesAnotherClient_IsRejected()
    {
        var fetch = await Fetcher(_ => Json(Doc(clientId: "https://other.example.com/oauth/client.json"))).FetchAsync(ClientId, CancellationToken.None);

        Assert.That(fetch.Failure, Is.EqualTo(ClientMetadataFailure.Rejected), "a document that is not the client's is no outage: the older copy must not stand in for it");
    }

    [TestCase("text/html")]
    [TestCase("text/plain")]
    [TestCase("application/xml")]
    [TestCase("application/jose")]
    public async Task Fetch_MediaTypeOtherThanJson_IsRefused(string mediaType)
    {
        var fetcher = Fetcher(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Doc(), Encoding.UTF8, mediaType) });

        Assert.That((await fetcher.FetchAsync(ClientId, CancellationToken.None)).Metadata, Is.Null);
    }

    [Test]
    public async Task Fetch_JsonWithCharset_IsAccepted()
    {
        var fetcher = Fetcher(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Doc(), Encoding.UTF8, "application/json") });

        Assert.That((await fetcher.FetchAsync(ClientId, CancellationToken.None)).Metadata, Is.Not.Null);
    }

    [Test]
    public async Task Fetch_NoMediaType_IsRefused()
    {
        var fetcher = Fetcher(_ =>
        {
            var content = new ByteArrayContent(Encoding.UTF8.GetBytes(Doc()));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });

        Assert.That((await fetcher.FetchAsync(ClientId, CancellationToken.None)).Metadata, Is.Null);
    }

    [Test]
    public async Task Fetch_DeclaredTooBig_IsRefusedBeforeReading()
    {
        var fetcher = Fetcher(_ =>
        {
            var padding = new string('a', ClientMetadataFetcher.MaxBytes + 1);
            return Json(Doc(extra: $",\"x\":\"{padding}\""));
        });

        Assert.That((await fetcher.FetchAsync(ClientId, CancellationToken.None)).Metadata, Is.Null);
    }

    [Test]
    public async Task Fetch_TooBigWithoutDeclaredLength_IsCutAndRefused()
    {
        // A server that streams without a Content-Length and does not stop.
        var fetcher = Fetcher(_ => JsonStream(new EndlessStream()));

        Assert.That((await fetcher.FetchAsync(ClientId, CancellationToken.None)).Metadata, Is.Null);
    }

    [Test]
    public async Task Fetch_JustUnderTheLimit_IsAccepted()
    {
        var fetcher = Fetcher(_ =>
        {
            var baseDoc = Doc(extra: ",\"x\":\"\"");
            var padding = new string('a', ClientMetadataFetcher.MaxBytes - Encoding.UTF8.GetByteCount(baseDoc) - 100);
            return Json(Doc(extra: $",\"x\":\"{padding}\""));
        });

        Assert.That((await fetcher.FetchAsync(ClientId, CancellationToken.None)).Metadata, Is.Not.Null);
    }

    [Test]
    public async Task Fetch_NotJson_IsRejected()
    {
        var fetcher = Fetcher(_ => Json("<html>not a document</html>"));

        var fetch = await fetcher.FetchAsync(ClientId, CancellationToken.None);

        Assert.That(fetch.Metadata, Is.Null);
        Assert.That(fetch.Failure, Is.EqualTo(ClientMetadataFailure.Rejected));
    }

    [Test]
    public async Task Fetch_NetworkFailure_IsUnavailable()
    {
        var fetcher = Fetcher(_ => throw new HttpRequestException("Connection refused."));

        var fetch = await fetcher.FetchAsync(ClientId, CancellationToken.None);

        Assert.That(fetch.Metadata, Is.Null);
        Assert.That(fetch.Failure, Is.EqualTo(ClientMetadataFailure.Unavailable));
    }

    [Test]
    public async Task Fetch_TheGuardRefusingTheConnection_IsRejected_EvenWhenTheHandlerWrapsIt()
    {
        // The handler passes on what the connect callback throws as the inner exception of its own: the refusal of the guard is found along the chain.
        var fetcher = Fetcher(_ => throw new HttpRequestException("An error occurred while sending the request.", new ClientMetadataBlockedException("not public")));

        var fetch = await fetcher.FetchAsync(ClientId, CancellationToken.None);

        Assert.That(fetch.Failure, Is.EqualTo(ClientMetadataFailure.Rejected), "a rule of the guard is no outage: asking again changes nothing");
    }

    [Test]
    public async Task Fetch_AWrappedFailureThatIsNotTheGuard_IsUnavailable()
    {
        var fetcher = Fetcher(_ => throw new HttpRequestException("An error occurred while sending the request.", new System.Net.Sockets.SocketException()));

        Assert.That((await fetcher.FetchAsync(ClientId, CancellationToken.None)).Failure, Is.EqualTo(ClientMetadataFailure.Unavailable));
    }

    [Test]
    public async Task Fetch_Timeout_IsUnavailable()
    {
        // The handler gives up the way a timeout does: an OperationCanceledException that the caller did not ask for.
        var fetcher = Fetcher(_ => throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout."));

        var fetch = await fetcher.FetchAsync(ClientId, CancellationToken.None);

        Assert.That(fetch.Metadata, Is.Null);
        Assert.That(fetch.Failure, Is.EqualTo(ClientMetadataFailure.Unavailable));
    }

    [Test]
    public async Task Fetch_ABodyThatBreaksOff_IsUnavailable_NotAnException()
    {
        // A connection that dies in the middle of the body (HttpIOException is an IOException), a chunked body that does not parse.
        var fetcher = Fetcher(_ => JsonStream(new BreakingStream(new System.IO.IOException("The response ended prematurely."))));

        var fetch = await fetcher.FetchAsync(ClientId, CancellationToken.None);

        Assert.That(fetch.Metadata, Is.Null);
        Assert.That(fetch.Failure, Is.EqualTo(ClientMetadataFailure.Unavailable));
    }

    [Test]
    public async Task Fetch_AnHttpIoExceptionWhileReading_IsUnavailable()
    {
        var fetcher = Fetcher(_ => JsonStream(new BreakingStream(new System.Net.Http.HttpIOException(System.Net.Http.HttpRequestError.ResponseEnded, "The response ended prematurely."))));

        Assert.That((await fetcher.FetchAsync(ClientId, CancellationToken.None)).Failure, Is.EqualTo(ClientMetadataFailure.Unavailable));
    }

    [Test]
    public async Task Fetch_CancelledByTheCaller_IsNotSwallowed()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var fetcher = Fetcher(_ => throw new OperationCanceledException(cts.Token));

        await Assert.CatchAsync<OperationCanceledException>(async () => await fetcher.FetchAsync(ClientId, cts.Token));
    }

    [Test]
    public async Task Fetch_SlowBody_IsStoppedByCancellation()
    {
        // The body never delivers a byte: a cancellation (here the caller's; the fetcher's own deadline is a token linked to it) ends the read.
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        var fetcher = Fetcher(_ => JsonStream(new StallingStream()));

        await Assert.CatchAsync<OperationCanceledException>(async () => await fetcher.FetchAsync(ClientId, cts.Token));
    }

    [Test]
    public async Task Fetch_SlowBody_IsStoppedByTheDeadlineOfTheClockOfTheApplication()
    {
        // The deadline of five seconds is a timer of the TimeProvider, so the test moves it with the clock instead of waiting for it.
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var fetcher = Fetcher(_ => JsonStream(new StallingStream()), time);

        var fetching = fetcher.FetchAsync(ClientId, CancellationToken.None);
        time.Advance(ClientMetadataFetcher.Timeout - TimeSpan.FromMilliseconds(1));
        Assert.That(await Task.WhenAny(fetching, Task.Delay(300)), Is.Not.SameAs(fetching), "a millisecond before the deadline the read still waits");

        time.Advance(TimeSpan.FromMilliseconds(1));
        var fetch = await fetching.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.That(fetch.Metadata, Is.Null);
        Assert.That(fetch.Failure, Is.EqualTo(ClientMetadataFailure.Unavailable), "a deadline is a timeout of the host, not an answer of no");
    }

    [Test]
    public async Task Fetch_AFastDocument_DoesNotWaitForTheDeadline()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();

        var fetch = await Fetcher(_ => Json(Doc()), time).FetchAsync(ClientId, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.That(fetch.Metadata, Is.Not.Null);
    }

    // --- helpers -------------------------------------------------------------------------------------------------------------

    private static ClientMetadataFetcher Fetcher(Func<HttpRequestMessage, HttpResponseMessage> respond, TimeProvider? time = null) =>
        new(new ClientMetadataHttpClient(new HttpClient(new StubHandler(respond))), OAuthRedirectUriPolicy.Default, time ?? TimeProvider.System, NullLogger<ClientMetadataFetcher>.Instance);

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    // A body of unknown length (a stream that cannot seek has no Content-Length).
    private static HttpResponseMessage JsonStream(Stream body)
    {
        var content = new StreamContent(body);
        content.Headers.ContentType = new("application/json");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }

    /// <summary>A body that delivers a few bytes and then fails the way a connection that dies does.</summary>
    private sealed class BreakingStream(Exception failure) : Stream
    {
        private bool _gaveSomething;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_gaveSomething)
            {
                throw failure;
            }

            _gaveSomething = true;
            buffer[offset] = (byte)'{';
            return 1;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class EndlessStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            Array.Fill(buffer, (byte)'a', offset, count);
            return count;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class StallingStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
