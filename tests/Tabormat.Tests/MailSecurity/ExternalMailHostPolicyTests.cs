using System.Net;
using System.Net.Sockets;

namespace Tabormat.Tests.MailSecurity;

/// <summary>
/// SSRF guard for the mail servers an organizer names (D-095): the SMTP test, the sending and the E5 poller. The resolver is a fake, so the
/// tests answer without a network.
/// </summary>
[TestFixtureSource(nameof(Adapters))]
public class ExternalMailHostPolicyTests(IMailHostPolicyAdapter adapter)
{
    public static IEnumerable<IMailHostPolicyAdapter> Adapters() => [new ApplicationPolicyAdapter()];

    // --- the address table -------------------------------------------------------------------------------------------------

    [TestCase("8.8.8.8")]
    [TestCase("1.1.1.1")]
    [TestCase("93.184.216.34")]
    [TestCase("100.63.255.255", TestName = "IsPublicAddress_JustBelowCgnat")]
    [TestCase("100.128.0.1", TestName = "IsPublicAddress_JustAboveCgnat")]
    [TestCase("172.15.255.255", TestName = "IsPublicAddress_JustBelow172_16")]
    [TestCase("172.32.0.1", TestName = "IsPublicAddress_JustAbove172_31")]
    [TestCase("169.253.1.1")]
    [TestCase("192.0.1.1")]
    [TestCase("192.169.0.1")]
    [TestCase("198.17.255.255")]
    [TestCase("198.20.0.1")]
    [TestCase("223.255.255.255")]
    [TestCase("2606:4700:4700::1111")]
    [TestCase("2a00:1450:4001:81b::200e")]
    [TestCase("2001:4860:4860::8888")]
    [TestCase("::ffff:8.8.8.8", TestName = "IsPublicAddress_MappedPublicIPv4")]
    public void IsPublicAddress_PublicAddress_IsAllowed(string address)
    {
        Assert.That(adapter.IsPublicAddress(IPAddress.Parse(address)), Is.True);
    }

    [TestCase("0.0.0.0", TestName = "IsPublicAddress_Unspecified")]
    [TestCase("0.1.2.3", TestName = "IsPublicAddress_ThisNetwork")]
    [TestCase("10.0.0.1", TestName = "IsPublicAddress_Rfc1918_10")]
    [TestCase("10.255.255.255")]
    [TestCase("100.64.0.1", TestName = "IsPublicAddress_Cgnat")]
    [TestCase("100.127.255.255")]
    [TestCase("127.0.0.1", TestName = "IsPublicAddress_Loopback")]
    [TestCase("127.255.255.254")]
    [TestCase("169.254.169.254", TestName = "IsPublicAddress_CloudMetadata")]
    [TestCase("169.254.0.1", TestName = "IsPublicAddress_LinkLocal")]
    [TestCase("172.16.0.1", TestName = "IsPublicAddress_Rfc1918_172")]
    [TestCase("172.31.255.255")]
    [TestCase("192.0.0.1", TestName = "IsPublicAddress_IetfProtocolAssignments")]
    [TestCase("192.0.2.1", TestName = "IsPublicAddress_TestNet1")]
    [TestCase("192.88.99.1", TestName = "IsPublicAddress_6to4Relay")]
    [TestCase("192.168.1.1", TestName = "IsPublicAddress_Rfc1918_192")]
    [TestCase("198.18.0.1", TestName = "IsPublicAddress_Benchmarking")]
    [TestCase("198.19.255.255")]
    [TestCase("198.51.100.1", TestName = "IsPublicAddress_TestNet2")]
    [TestCase("203.0.113.1", TestName = "IsPublicAddress_TestNet3")]
    [TestCase("224.0.0.1", TestName = "IsPublicAddress_Multicast")]
    [TestCase("239.255.255.255")]
    [TestCase("240.0.0.1", TestName = "IsPublicAddress_Reserved")]
    [TestCase("255.255.255.255", TestName = "IsPublicAddress_Broadcast")]
    [TestCase("::", TestName = "IsPublicAddress_UnspecifiedIPv6")]
    [TestCase("::1", TestName = "IsPublicAddress_LoopbackIPv6")]
    [TestCase("fe80::1", TestName = "IsPublicAddress_LinkLocalIPv6")]
    [TestCase("fc00::1", TestName = "IsPublicAddress_UniqueLocalFc00")]
    [TestCase("fd12:3456:789a::1", TestName = "IsPublicAddress_UniqueLocalFd")]
    [TestCase("ff02::1", TestName = "IsPublicAddress_MulticastIPv6")]
    [TestCase("fec0::1", TestName = "IsPublicAddress_SiteLocal")]
    [TestCase("::ffff:10.0.0.1", TestName = "IsPublicAddress_MappedPrivateIPv4")]
    [TestCase("::ffff:127.0.0.1", TestName = "IsPublicAddress_MappedLoopback")]
    [TestCase("::ffff:169.254.169.254", TestName = "IsPublicAddress_MappedCloudMetadata")]
    [TestCase("::ffff:192.168.1.1")]
    [TestCase("::10.0.0.1", TestName = "IsPublicAddress_IPv4Compatible")]
    [TestCase("64:ff9b::a00:1", TestName = "IsPublicAddress_Nat64OfPrivateIPv4")]
    [TestCase("64:ff9b::808:808", TestName = "IsPublicAddress_Nat64OfPublicIPv4IsStillRefused")]
    [TestCase("2001:db8::1", TestName = "IsPublicAddress_DocumentationIPv6")]
    [TestCase("2001::1", TestName = "IsPublicAddress_Teredo")]
    [TestCase("2002:a00:1::1", TestName = "IsPublicAddress_6to4OfPrivateIPv4")]
    [TestCase("3fff::1", TestName = "IsPublicAddress_DocumentationIPv6Rfc9637")]
    [TestCase("100::1", TestName = "IsPublicAddress_DiscardPrefix")]
    public void IsPublicAddress_NonPublicAddress_IsRefused(string address)
    {
        Assert.That(adapter.IsPublicAddress(IPAddress.Parse(address)), Is.False);
    }

    // --- the host and the port ----------------------------------------------------------------------------------------------

    private static FakeMailHostResolver Public(string host = "smtp.example.com") => new FakeMailHostResolver().Answer(host, "93.184.216.34");

    [Test]
    public async Task APublicDottedName_IsAllowed_AndCarriesTheNameThePortAndTheCheckedAddresses()
    {
        var outcome = await adapter.ValidateAsync(Public(), false, "smtp.example.com", 587, "Smtp");

        Assert.That(outcome.Allowed, Is.True);
        Assert.That((outcome.Host, outcome.Port), Is.EqualTo(("smtp.example.com", 587)));
        Assert.That(outcome.Addresses!.Select(a => a.ToString()), Is.EqualTo(new[] { "93.184.216.34" }));
    }

    [Test]
    public async Task TheName_IsNormalized_TrailingDotCaseAndWhitespace()
    {
        var resolver = Public();

        var outcome = await adapter.ValidateAsync(resolver, false, "  SMTP.Example.COM. ", 465, "Smtp");

        Assert.That(outcome.Host, Is.EqualTo("smtp.example.com"));
        Assert.That(resolver.Asked, Is.EqualTo(new[] { "smtp.example.com" }));
    }

    [Test]
    public async Task AUnicodeName_IsResolvedAsPunycode()
    {
        var resolver = Public("smtp.xn--pklad-zsa96e.cz");

        var outcome = await adapter.ValidateAsync(resolver, false, "smtp.příklad.cz", 587, "Smtp");

        Assert.That(outcome.Host, Is.EqualTo("smtp.xn--pklad-zsa96e.cz"));
    }

    [TestCase("mailpit")]
    [TestCase("postgres")]
    [TestCase("localhost")]
    [TestCase("localhost.")]
    [TestCase("db.localhost")]
    [TestCase("printer.local")]
    [TestCase("rabbitmq.internal")]
    [TestCase("nas.lan")]
    [TestCase("router.home.arpa")]
    [TestCase("srv.corp")]
    public async Task AnInternalName_IsRefusedWithoutAskingDns(string host)
    {
        var resolver = new FakeMailHostResolver().Answer(host.TrimEnd('.'), "93.184.216.34");

        var outcome = await adapter.ValidateAsync(resolver, false, host, 587, "Smtp");

        Assert.That(outcome.Rejection, Is.EqualTo("InternalHostName"));
        Assert.That(resolver.Asked, Is.Empty, "no DNS query for a name that is refused by its shape");
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("smtp.example.com/path")]
    [TestCase("http://smtp.example.com")]
    [TestCase("user@smtp.example.com")]
    [TestCase("smtp.example.com:587")]
    [TestCase("smtp example.com")]
    [TestCase("smtp.exa_mple.com")]
    [TestCase("-smtp.example.com")]
    [TestCase("smtp..example.com")]
    [TestCase("smtp.example.com%eth0")]
    [TestCase("smtp.example.com\r\nRCPT TO:<x@y>")]
    public async Task ANonsenseHost_IsRefusedAsInvalid(string host)
    {
        var outcome = await adapter.ValidateAsync(Public(), false, host, 587, "Smtp");

        Assert.That(outcome.Rejection, Is.EqualTo("InvalidHost"));
    }

    [Test]
    public async Task ATooLongName_IsRefusedAsInvalid()
    {
        var host = string.Join('.', Enumerable.Repeat(new string('a', 60), 5)) + ".com";

        Assert.That((await adapter.ValidateAsync(Public(), false, host, 587, "Smtp")).Rejection, Is.EqualTo("InvalidHost"));
    }

    [TestCase("93.184.216.34", 587)]
    [TestCase("[2606:4700:4700::1111]", 465)]
    public async Task APublicIpLiteral_IsAllowed_WithoutDns(string host, int port)
    {
        var resolver = new FakeMailHostResolver();

        var outcome = await adapter.ValidateAsync(resolver, false, host, port, "Smtp");

        Assert.That(outcome.Allowed, Is.True);
        Assert.That(resolver.Asked, Is.Empty);
        Assert.That(outcome.Addresses, Has.Count.EqualTo(1));
    }

    [TestCase("127.0.0.1")]
    [TestCase("10.1.2.3")]
    [TestCase("169.254.169.254")]
    [TestCase("192.168.0.10")]
    [TestCase("0.0.0.0")]
    [TestCase("[::1]")]
    [TestCase("::1")]
    [TestCase("fd00::5")]
    [TestCase("::ffff:10.0.0.1")]
    [TestCase("[::ffff:169.254.169.254]")]
    // The same addresses in the notations the parser accepts: decimal, hex, octal-ish and short forms.
    [TestCase("2130706433", TestName = "AnIpLiteralOfPrivateAddress_DecimalLoopback")]
    [TestCase("0x7f.0.0.1", TestName = "AnIpLiteralOfPrivateAddress_HexLoopback")]
    [TestCase("127.1", TestName = "AnIpLiteralOfPrivateAddress_ShortLoopback")]
    [TestCase("3232235777", TestName = "AnIpLiteralOfPrivateAddress_DecimalPrivate")]
    public async Task AnIpLiteralOfANonPublicAddress_IsRefused(string host)
    {
        var outcome = await adapter.ValidateAsync(new FakeMailHostResolver(), false, host, 587, "Smtp");

        Assert.That(outcome.Rejection, Is.EqualTo("AddressNotAllowed"));
    }

    [TestCase("10.0.0.5")]
    [TestCase("127.0.0.1")]
    [TestCase("169.254.169.254")]
    [TestCase("::1")]
    [TestCase("fd00::5")]
    [TestCase("::ffff:10.0.0.5")]
    public async Task ANameThatResolvesToANonPublicAddress_IsRefused(string resolved)
    {
        var resolver = new FakeMailHostResolver().Answer("evil.example.com", resolved);

        var outcome = await adapter.ValidateAsync(resolver, false, "evil.example.com", 587, "Smtp");

        Assert.That(outcome.Rejection, Is.EqualTo("AddressNotAllowed"));
    }

    // One forbidden address among public ones refuses the host, otherwise a name could hide an internal address next to a public one.
    [Test]
    public async Task ANameWithOneNonPublicAddressAmongPublicOnes_IsRefused()
    {
        var resolver = new FakeMailHostResolver().Answer("mixed.example.com", "93.184.216.34", "10.0.0.5", "2606:4700:4700::1111");

        Assert.That((await adapter.ValidateAsync(resolver, false, "mixed.example.com", 587, "Smtp")).Rejection, Is.EqualTo("AddressNotAllowed"));
    }

    [Test]
    public async Task ANameThatDoesNotResolve_IsRefusedAsNotResolvable()
    {
        var outcome = await adapter.ValidateAsync(new FakeMailHostResolver(), false, "nowhere.example.com", 587, "Smtp");

        Assert.That(outcome.Rejection, Is.EqualTo("NotResolvable"));
    }

    // DNS rebinding: the answer changes after the check. Every validation asks again (a second answer that is internal is refused), and the
    // endpoint of the first, passed check carries the addresses it checked, which is what the connection uses.
    [Test]
    public async Task Rebinding_EachCheckResolvesAgain_AndTheEndpointKeepsTheCheckedAddresses()
    {
        var resolver = new FakeMailHostResolver().Answer("rebind.example.com", "93.184.216.34").Answer("rebind.example.com", "127.0.0.1");

        var first = await adapter.ValidateAsync(resolver, false, "rebind.example.com", 587, "Smtp");
        var second = await adapter.ValidateAsync(resolver, false, "rebind.example.com", 587, "Smtp");

        Assert.That(first.Allowed, Is.True);
        Assert.That(first.Addresses!.Select(a => a.ToString()), Is.EqualTo(new[] { "93.184.216.34" }));
        Assert.That(second.Rejection, Is.EqualTo("AddressNotAllowed"));
    }

    [TestCase("Smtp", 25)]
    [TestCase("Smtp", 465)]
    [TestCase("Smtp", 587)]
    [TestCase("Smtp", 2525)]
    [TestCase("Imap", 993)]
    [TestCase("Imap", 143)]
    [TestCase("Pop3", 995)]
    [TestCase("Pop3", 110)]
    public async Task AStandardPortOfTheProtocol_IsAllowed(string protocol, int port)
    {
        Assert.That((await adapter.ValidateAsync(Public(), false, "smtp.example.com", port, protocol)).Allowed, Is.True);
    }

    [TestCase("Smtp", 22)]
    [TestCase("Smtp", 80)]
    [TestCase("Smtp", 443)]
    [TestCase("Smtp", 1025)]
    [TestCase("Smtp", 3306)]
    [TestCase("Smtp", 5432)]
    [TestCase("Smtp", 5672)]
    [TestCase("Smtp", 143)]
    [TestCase("Smtp", 993)]
    [TestCase("Imap", 587)]
    [TestCase("Imap", 995)]
    [TestCase("Pop3", 993)]
    [TestCase("Pop3", 143)]
    [TestCase("Smtp", 0)]
    [TestCase("Smtp", -1)]
    [TestCase("Smtp", 65536)]
    public async Task APortThatIsNotStandardForTheProtocol_IsRefused(string protocol, int port)
    {
        var resolver = Public();

        var outcome = await adapter.ValidateAsync(resolver, false, "smtp.example.com", port, protocol);

        Assert.That(outcome.Rejection, Is.EqualTo("PortNotAllowed"));
        Assert.That(resolver.Asked, Is.Empty, "the port is checked before any DNS query");
    }

    // --- the dev/e2e relaxation ---------------------------------------------------------------------------------------------

    [Test]
    public async Task Relaxed_ATestServerOnAPrivateAddressWithASingleLabelNameAndAnyPort_IsAllowed()
    {
        var resolver = new FakeMailHostResolver().Answer("mailpit", "172.18.0.5");

        var outcome = await adapter.ValidateAsync(resolver, true, "mailpit", 1025, "Smtp");

        Assert.That(outcome.Allowed, Is.True);
        Assert.That(outcome.Addresses!.Single().ToString(), Is.EqualTo("172.18.0.5"));
    }

    [Test]
    public async Task Relaxed_LoopbackLiteral_IsAllowed()
    {
        Assert.That((await adapter.ValidateAsync(new FakeMailHostResolver(), true, "127.0.0.1", 4025, "Smtp")).Allowed, Is.True);
    }

    [TestCase("a b")]
    [TestCase("")]
    [TestCase("http://mailpit")]
    public async Task Relaxed_NonsenseHost_IsStillRefused(string host)
    {
        Assert.That((await adapter.ValidateAsync(new FakeMailHostResolver(), true, host, 1025, "Smtp")).Rejection, Is.EqualTo("InvalidHost"));
    }

    [TestCase(0)]
    [TestCase(65536)]
    public async Task Relaxed_ANonexistentPort_IsStillRefused(int port)
    {
        var resolver = new FakeMailHostResolver().Answer("mailpit", "172.18.0.5");

        Assert.That((await adapter.ValidateAsync(resolver, true, "mailpit", port, "Smtp")).Rejection, Is.EqualTo("PortNotAllowed"));
    }

    [Test]
    public async Task Relaxed_ANameThatDoesNotResolve_IsStillRefused()
    {
        Assert.That((await adapter.ValidateAsync(new FakeMailHostResolver(), true, "mailpit", 1025, "Smtp")).Rejection, Is.EqualTo("NotResolvable"));
    }

    // --- the connection -----------------------------------------------------------------------------------------------------

    // The connection goes to the checked address, never to the name: a name that does not resolve anywhere still connects, because
    // the connector is not asked to resolve it.
    [Test]
    public async Task Connector_ConnectsToTheCheckedAddressAndNeverResolvesTheName()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var remote = await adapter.ConnectAsync("rebinding.invalid", port, [IPAddress.Loopback]);

        Assert.That((remote.Address, remote.Port), Is.EqualTo((IPAddress.Loopback, port)));
    }

    [Test]
    public async Task Connector_AnAddressThatRefuses_FallsThroughToTheNextOne()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var remote = await adapter.ConnectAsync("smtp.example.com", port, [IPAddress.IPv6Loopback, IPAddress.Loopback]);

        Assert.That(remote.Address, Is.EqualTo(IPAddress.Loopback));
    }

    [Test]
    public async Task Connector_NoAddressConnects_ThrowsTheSocketError()
    {
        int port;
        using (var closed = new TcpListener(IPAddress.Loopback, 0))
        {
            closed.Start();
            port = ((IPEndPoint)closed.LocalEndpoint).Port;
        }

        await Assert.ThrowsAsync<SocketException>(() => adapter.ConnectAsync("smtp.example.com", port, [IPAddress.Loopback]));
    }
}
