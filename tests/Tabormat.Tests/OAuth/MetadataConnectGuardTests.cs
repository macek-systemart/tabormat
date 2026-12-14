using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Tabormat.Application.Security;
using Tabormat.Infrastructure.OAuth;

namespace Tabormat.Tests.OAuth;

/// <summary>
/// The SSRF guard of the download of a client ID metadata document (D-108): the address a connection goes to is resolved and checked at the moment of
/// the connect and the socket is opened to exactly those addresses (no second resolution that DNS rebinding could change).
/// </summary>
[TestFixture]
public class MetadataConnectGuardTests
{
    private const string Host = "metadata.example.com";

    // --- the check ------------------------------------------------------------------------------------------------------------

    [TestCase("8.8.8.8")]
    [TestCase("93.184.216.34")]
    [TestCase("2606:4700:4700::1111")]
    public async Task Resolve_PublicAddress_IsAllowed(string address)
    {
        var guard = new MetadataConnectGuard(new ScriptedResolver(IPAddress.Parse(address)));

        var addresses = await guard.ResolveAsync(Host, 443, CancellationToken.None);

        Assert.That(addresses, Is.EqualTo(new[] { IPAddress.Parse(address) }));
    }

    [TestCase("127.0.0.1")]
    [TestCase("10.0.0.5")]
    [TestCase("172.16.0.1")]
    [TestCase("192.168.1.1")]
    [TestCase("169.254.169.254")]
    [TestCase("100.64.0.1")]
    [TestCase("0.0.0.0")]
    [TestCase("::1")]
    [TestCase("fe80::1")]
    [TestCase("fc00::1")]
    [TestCase("::ffff:127.0.0.1")]
    [TestCase("::ffff:10.0.0.1")]
    public async Task Resolve_NonPublicAddress_IsRefused(string address)
    {
        var guard = new MetadataConnectGuard(new ScriptedResolver(IPAddress.Parse(address)));

        await Assert.CatchAsync<HttpRequestException>(async () => await guard.ResolveAsync(Host, 443, CancellationToken.None));
    }

    [Test]
    public async Task Resolve_OneNonPublicAddressAmongPublicOnes_RefusesTheWholeHost()
    {
        // A host with a public and a private record: connecting to "the first working one" could end on the private one.
        var guard = new MetadataConnectGuard(new ScriptedResolver(IPAddress.Parse("8.8.8.8"), IPAddress.Parse("10.0.0.1")));

        await Assert.CatchAsync<HttpRequestException>(async () => await guard.ResolveAsync(Host, 443, CancellationToken.None));
    }

    [Test]
    public async Task Resolve_NoAddress_IsRefused()
    {
        var guard = new MetadataConnectGuard(new ScriptedResolver());

        await Assert.CatchAsync<HttpRequestException>(async () => await guard.ResolveAsync(Host, 443, CancellationToken.None));
    }

    [TestCase(80)]
    [TestCase(8443)]
    [TestCase(22)]
    [TestCase(5432)]
    [TestCase(0)]
    public async Task Resolve_PortOtherThan443_IsRefusedWithoutResolving(int port)
    {
        var resolver = new ScriptedResolver(IPAddress.Parse("8.8.8.8"));
        var guard = new MetadataConnectGuard(resolver);

        await Assert.CatchAsync<HttpRequestException>(async () => await guard.ResolveAsync(Host, port, CancellationToken.None));
        Assert.That(resolver.Calls, Is.Zero);
    }

    [TestCase("127.0.0.1")]
    [TestCase("2130706433", TestName = "Resolve_DecimalLoopback")]
    [TestCase("0x7f000001", TestName = "Resolve_HexLoopback")]
    [TestCase("127.1", TestName = "Resolve_ShortLoopback")]
    [TestCase("0177.0.0.1", TestName = "Resolve_OctalLoopback")]
    [TestCase("169.254.169.254")]
    [TestCase("::1")]
    [TestCase("::ffff:169.254.169.254")]
    public async Task Resolve_AddressLiteralOfANonPublicHost_IsRefusedWithoutAskingDns(string literal)
    {
        var resolver = new ScriptedResolver(IPAddress.Parse("8.8.8.8"));
        var guard = new MetadataConnectGuard(resolver);

        await Assert.CatchAsync<HttpRequestException>(async () => await guard.ResolveAsync(literal, 443, CancellationToken.None));
        Assert.That(resolver.Calls, Is.Zero, "an address literal is never resolved, its own address is checked");
    }

    [Test]
    public async Task Resolve_PublicAddressLiteral_IsAllowedWithoutAskingDns()
    {
        var resolver = new ScriptedResolver(IPAddress.Parse("10.0.0.1"));
        var guard = new MetadataConnectGuard(resolver);

        var addresses = await guard.ResolveAsync("8.8.8.8", 443, CancellationToken.None);

        Assert.That(addresses, Is.EqualTo(new[] { IPAddress.Parse("8.8.8.8") }));
        Assert.That(resolver.Calls, Is.Zero);
    }

    // --- the connection -------------------------------------------------------------------------------------------------------

    [Test]
    public async Task Connect_HostThatResolvesToALoopbackAddress_IsAnHttpRequestException()
    {
        var resolver = new ScriptedResolver(IPAddress.Loopback);
        using var http = ClientMetadataHttpClient.Create(new MetadataConnectGuard(resolver)).Client;

        await Assert.CatchAsync<HttpRequestException>(async () => await http.GetAsync($"https://{Host}/client.json"));
        Assert.That(resolver.Calls, Is.EqualTo(1));
    }

    [Test]
    public async Task Connect_GoesToTheCheckedAddress_AndResolvesOnlyOnce()
    {
        using var server = new OneShotServer();
        // The resolver answers the loopback address once and a different (unroutable) address afterwards, as DNS rebinding would: the request can
        // only arrive when the address that was checked is the address that was used.
        var resolver = new ScriptedResolver(IPAddress.Loopback) { AfterFirstCall = [IPAddress.Parse("192.0.2.1")] };
        var guard = new MetadataConnectGuard(resolver, IPAddress.IsLoopback, server.Port);
        using var http = ClientMetadataHttpClient.Create(guard).Client;

        using var response = await http.GetAsync($"http://{Host}:{server.Port}/client.json");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo("{}"));
        Assert.That(resolver.Calls, Is.EqualTo(1), "one resolution per connection: the check and the connect share its answer");
        Assert.That(resolver.Hosts, Is.EqualTo(new[] { Host }));
        Assert.That(server.Request, Does.Contain($"Host: {Host}:{server.Port}"), "the request still names the original host (TLS and Host header)");
    }

    [Test]
    public async Task Connect_TriesTheNextCheckedAddress_WhenTheFirstDoesNotAnswer()
    {
        using var server = new OneShotServer();
        // Both are loopback addresses; ::1 is not listened on, 127.0.0.1 is.
        var resolver = new ScriptedResolver(IPAddress.IPv6Loopback, IPAddress.Loopback);
        var guard = new MetadataConnectGuard(resolver, IPAddress.IsLoopback, server.Port);
        using var http = ClientMetadataHttpClient.Create(guard).Client;

        using var response = await http.GetAsync($"http://{Host}:{server.Port}/client.json");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task Connect_ARedirect_IsNotFollowed_ByTheHandlerTheApplicationUses()
    {
        // The fake handlers of the fetcher tests answer 302 and the fetcher refuses it; this proves the other half: the real handler returns the 302 as it is.
        // The Location names a host the guard would allow, so a handler that followed it would not be stopped by anything but its own setting.
        using var server = new OneShotServer(status: "302 Found", extraHeaders: "Location: http://elsewhere.example/other.json\r\n");
        var resolver = new ScriptedResolver(IPAddress.Loopback);
        var guard = new MetadataConnectGuard(resolver, IPAddress.IsLoopback, server.Port);
        using var http = ClientMetadataHttpClient.Create(guard).Client;

        using var response = await http.GetAsync($"http://{Host}:{server.Port}/client.json");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Found));
        Assert.That(response.Headers.Location?.ToString(), Is.EqualTo("http://elsewhere.example/other.json"));
        Assert.That(resolver.Hosts, Is.EqualTo(new[] { Host }), "exactly one request: the target of the redirect was never resolved, let alone asked");
    }

    [Test]
    public async Task Connect_NothingListening_IsAnHttpRequestException()
    {
        var port = FreePort();
        var guard = new MetadataConnectGuard(new ScriptedResolver(IPAddress.Loopback), IPAddress.IsLoopback, port);
        using var http = ClientMetadataHttpClient.Create(guard).Client;

        await Assert.CatchAsync<HttpRequestException>(async () => await http.GetAsync($"http://{Host}:{port}/client.json"));
    }

    [Test]
    public async Task Fetcher_HostBehindANonPublicAddress_ReturnsNull()
    {
        var guard = new MetadataConnectGuard(new ScriptedResolver(IPAddress.Parse("169.254.169.254")));
        var fetcher = new ClientMetadataFetcher(ClientMetadataHttpClient.Create(guard), OAuthRedirectUriPolicy.Default, TimeProvider.System, NullLogger<ClientMetadataFetcher>.Instance);

        var fetch = await fetcher.FetchAsync($"https://{Host}/oauth/client.json", CancellationToken.None);

        Assert.That(fetch.Metadata, Is.Null);
        Assert.That(fetch.Failure, Is.EqualTo(ClientMetadataFailure.Rejected), "the guard refused it through the wrapping of a real handler: a rule, not an outage");
    }

    // --- the guard as the application wires it ----------------------------------------------------------------------------------

    /// <summary>
    /// The container of the application (<c>AddOAuthServer</c>) with only the resolver of host names replaced by a scripted one. What this proves, which a test
    /// that builds the fetcher by hand does not: the guard is the one the application really puts in the handler of the one HttpClient of the fetcher, so a
    /// refactoring of the registration that dropped it (or gave the fetcher a plain HttpClient) would fail here.
    /// </summary>
    private static ServiceProvider ProductionContainer(ScriptedResolver resolver)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IMailHostResolver>(resolver);
        services.AddOAuthServer(new ConfigurationBuilder().Build());
        return services.BuildServiceProvider();
    }

    [TestCase("10.0.0.5")]
    [TestCase("127.0.0.1")]
    [TestCase("169.254.169.254")]
    [TestCase("192.168.0.10")]
    [TestCase("::1")]
    [TestCase("::ffff:10.0.0.5")]
    [TestCase("fd00::1")]
    public async Task ProductionWiring_AHostThatResolvesToANonPublicAddress_IsRejected_AfterOneResolution(string address)
    {
        var resolver = new ScriptedResolver(IPAddress.Parse(address));
        await using var provider = ProductionContainer(resolver);

        var fetch = await provider.GetRequiredService<IClientMetadataFetcher>().FetchAsync($"https://{Host}/oauth/client.json", CancellationToken.None);

        Assert.That(fetch.Metadata, Is.Null);
        Assert.That(fetch.Failure, Is.EqualTo(ClientMetadataFailure.Rejected), "a rule of the guard, not an outage of the host");
        Assert.That(resolver.Calls, Is.EqualTo(1), "the name is resolved once, by the guard, where the connection is made");
        Assert.That(resolver.Hosts, Is.EqualTo(new[] { Host }));
    }

    [Test]
    public async Task ProductionWiring_AHostWithOneNonPublicAddressAmongPublicOnes_IsRejected()
    {
        var resolver = new ScriptedResolver(IPAddress.Parse("93.184.216.34"), IPAddress.Parse("10.0.0.5"));
        await using var provider = ProductionContainer(resolver);

        var fetch = await provider.GetRequiredService<IClientMetadataFetcher>().FetchAsync($"https://{Host}/oauth/client.json", CancellationToken.None);

        Assert.That(fetch.Failure, Is.EqualTo(ClientMetadataFailure.Rejected), "one forbidden address refuses the whole host");
        Assert.That(resolver.Calls, Is.EqualTo(1));
    }

    [Test]
    public async Task ProductionWiring_AnotherPortThanTheDefault_NeverReachesTheResolver()
    {
        var resolver = new ScriptedResolver(IPAddress.Parse("93.184.216.34"));
        await using var provider = ProductionContainer(resolver);

        var fetch = await provider.GetRequiredService<IClientMetadataFetcher>().FetchAsync($"https://{Host}:8443/oauth/client.json", CancellationToken.None);

        Assert.That(fetch.Failure, Is.EqualTo(ClientMetadataFailure.Rejected));
        Assert.That(resolver.Calls, Is.Zero, "the address is refused before any network is touched");
    }

    [Test]
    public async Task ProductionWiring_ADomainThatDoesNotResolve_IsUnavailable_NotARuleOfTheGuard()
    {
        var resolver = new ScriptedResolver();
        await using var provider = ProductionContainer(resolver);

        var fetch = await provider.GetRequiredService<IClientMetadataFetcher>().FetchAsync($"https://{Host}/oauth/client.json", CancellationToken.None);

        Assert.That(fetch.Failure, Is.EqualTo(ClientMetadataFailure.Unavailable), "an empty answer of DNS may be a hiccup: an older copy may stand in for a while");
        Assert.That(resolver.Calls, Is.EqualTo(1));
    }

    [Test]
    public void HttpClient_HasTheFiveSecondDeadline()
    {
        var client = ClientMetadataHttpClient.Create(new MetadataConnectGuard(new ScriptedResolver())).Client;

        Assert.That(client.Timeout, Is.EqualTo(ClientMetadataFetcher.Timeout));
    }

    [Test]
    public void Handler_TheCheckOfTheCertificate_FetchesNothing()
    {
        // The certificate of the host an anonymous caller named can name URLs of its own (AIA: the issuer's certificate, a CRL, an OCSP responder); the chain
        // builder would fetch them with a client of its own, past the guard: a blind SSRF into the network of the server (the same rule as ExternalMailTls).
        using var handler = ClientMetadataHttpClient.CreateHandler(new MetadataConnectGuard(new ScriptedResolver()));
        var options = handler.SslOptions;

        Assert.Multiple(() =>
        {
            Assert.That(handler.ConnectCallback, Is.Not.Null, "the connections still go through the guard");
            Assert.That(options.CertificateChainPolicy, Is.Not.Null, "the policy of the platform is replaced by one that cannot reach the network");
            Assert.That(options.CertificateChainPolicy!.DisableCertificateDownloads, Is.True, "no AIA download of the issuer's certificate");
            Assert.That(options.CertificateChainPolicy.RevocationMode, Is.EqualTo(X509RevocationMode.NoCheck), "no CRL, no OCSP");
            Assert.That(options.CertificateRevocationCheckMode, Is.EqualTo(X509RevocationMode.NoCheck));
        });
    }

    // --- helpers --------------------------------------------------------------------------------------------------------------

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    private sealed class ScriptedResolver(params IPAddress[] addresses) : IMailHostResolver
    {
        public int Calls { get; private set; }

        public List<string> Hosts { get; } = [];

        /// <summary>What the second and later calls answer (DNS rebinding); the first call answers the constructor's addresses.</summary>
        public IPAddress[]? AfterFirstCall { get; init; }

        public Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken)
        {
            Calls++;
            Hosts.Add(host);
            return Task.FromResult<IReadOnlyList<IPAddress>>(Calls > 1 && AfterFirstCall is not null ? AfterFirstCall : addresses);
        }
    }

    /// <summary>
    /// A server on a loopback port that answers one request (with <paramref name="status"/> and a JSON body, and the extra header lines, each ending in CRLF)
    /// and remembers what it received. It listens for one connection only: whoever asks again, a redirect followed for instance, finds nobody.
    /// </summary>
    private sealed class OneShotServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly string _body;
        private readonly string _status;
        private readonly string _extraHeaders;
        private readonly Task _serving;

        public OneShotServer(string body = "{}", string status = "200 OK", string extraHeaders = "")
        {
            _body = body;
            _status = status;
            _extraHeaders = extraHeaders;
            _listener.Start();
            _serving = Serve();
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public string Request { get; private set; } = string.Empty;

        private async Task Serve()
        {
            try
            {
                using var client = await _listener.AcceptTcpClientAsync();
                var stream = client.GetStream();
                var buffer = new byte[4096];
                var text = new StringBuilder();
                while (!text.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
                {
                    var read = await stream.ReadAsync(buffer);
                    if (read == 0)
                    {
                        break;
                    }

                    text.Append(Encoding.ASCII.GetString(buffer, 0, read));
                }

                Request = text.ToString();
                var bytes = Encoding.UTF8.GetBytes(_body);
                var head = $"HTTP/1.1 {_status}\r\nContent-Type: application/json\r\n{_extraHeaders}Content-Length: {bytes.Length}\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
                await stream.WriteAsync(bytes);
                await stream.FlushAsync();
            }
            catch (Exception ex) when (ex is ObjectDisposedException or SocketException or IOException or InvalidOperationException)
            {
                // The test finished (or never connected) and stopped the listener.
            }
        }

        public void Dispose()
        {
            _listener.Stop();
            _serving.Wait(TimeSpan.FromSeconds(5));
        }
    }
}
