using System.Net.Security;
using System.Reflection;
using MailKit.Net.Imap;
using MailKit.Net.Smtp;
using MailKit.Security;
using Tabormat.Infrastructure.MailSending;
using Tabormat.Tests.TestDoubles;
using InfrastructureClients = Tabormat.Infrastructure.Services;

namespace Tabormat.Tests.MailSending;

/// <summary>
/// What a client really does in a handshake when the server shows only its own certificate and the certificate names the address to fetch the issuer's
/// certificate from (AIA; a CRL and an OCSP responder are the same kind of address): the handshake runs against a real TLS server with a certificate chain of
/// the test, and the HTTP listener the certificate names records what the client asked it. The check fails either way (the root is nobody's); what the tests
/// ask is whether the platform's network went to an address the organizer chose. The stock client is the control that the request is made when nothing stops
/// it. The options of the clients are in <see cref="ExternalMailTlsTests"/>; the STARTTLS path is not here (the scripted servers do not speak it), it takes
/// the same override.
/// </summary>
[TestFixture]
public class ExternalMailTlsHandshakeTests
{
    private const string Host = "mail.orlici.example";

    private static CancellationToken Timeout() => new CancellationTokenSource(TimeSpan.FromSeconds(60)).Token;

    // The client's callback is set the way the connector does it, and it refuses the certificate: the callback being reached is the proof that the
    // handshake got to the point where the client judges the certificate; the length of the chain it was given is how far the client went to build it.
    private static RemoteCertificateValidationCallback Reaching(List<int> chains) => (_, _, chain, _) =>
    {
        chains.Add(chain!.ChainElements.Count);
        return false;
    };

    private static async Task<int> HandshakeAsync(List<int> chains, Func<Task> connect)
    {
        await Assert.ThrowsAsync<SslHandshakeException>(async () => await connect());
        Assert.That(chains, Has.Count.EqualTo(1), "the handshake has to reach the point where the client judges the certificate");
        return chains[0];
    }

    private static SmtpClient ClientOf(SmtpClientWrapper wrapper) =>
        (SmtpClient)typeof(SmtpClientWrapper).GetField("_client", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(wrapper)!;

    // The listener notes a request when it has read it, which is before the client has its answer and so before its callback: a pause is enough.
    private static async Task<IReadOnlyList<string>> RequestsOfTheClientAsync(TlsAiaProbe probe)
    {
        await Task.Delay(300);
        return probe.RequestedByTheClient;
    }

    [Test]
    public async Task Control_TheStockImapClient_FetchesTheIssuerFromTheAddressInTheCertificate()
    {
        await using var probe = new TlsAiaProbe(Host);
        var chains = new List<int>();
        using var client = new ImapClient { Timeout = 20_000, ServerCertificateValidationCallback = Reaching(chains) };

        var chain = await HandshakeAsync(chains, async () =>
            await client.ConnectAsync(await probe.ConnectPipeAsync(), Host, 993, SecureSocketOptions.SslOnConnect, Timeout()));

        Assert.Multiple(async () =>
        {
            Assert.That(await RequestsOfTheClientAsync(probe), Is.Not.Empty, "the probe is only worth something if the stock client reaches the address");
            Assert.That(chain, Is.GreaterThan(1), "the chain goes through the issuer it fetched");
        });
    }

    [Test]
    public async Task Imap_TheClientOfAnOrganizersServer_DoesNotFetchTheIssuerFromTheAddressInTheCertificate()
    {
        await using var probe = new TlsAiaProbe(Host);
        var chains = new List<int>();
        using var client = new InfrastructureClients.ExternalImapClient { Timeout = 20_000, ServerCertificateValidationCallback = Reaching(chains) };

        var chain = await HandshakeAsync(chains, async () =>
            await client.ConnectAsync(await probe.ConnectPipeAsync(), Host, 993, SecureSocketOptions.SslOnConnect, Timeout()));

        Assert.Multiple(async () =>
        {
            Assert.That(await RequestsOfTheClientAsync(probe), Is.Empty);
            Assert.That(chain, Is.EqualTo(1), "the chain is only the certificate the server showed");
        });
    }

    [Test]
    public async Task Pop3_TheClientOfAnOrganizersServer_DoesNotFetchTheIssuerFromTheAddressInTheCertificate()
    {
        await using var probe = new TlsAiaProbe(Host);
        var chains = new List<int>();
        using var client = new InfrastructureClients.ExternalPop3Client { Timeout = 20_000, ServerCertificateValidationCallback = Reaching(chains) };

        var chain = await HandshakeAsync(chains, async () =>
            await client.ConnectAsync(await probe.ConnectPipeAsync(), Host, 995, SecureSocketOptions.SslOnConnect, Timeout()));

        Assert.Multiple(async () =>
        {
            Assert.That(await RequestsOfTheClientAsync(probe), Is.Empty);
            Assert.That(chain, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Smtp_TheClientOfTheTestOfAnOrganizersServer_DoesNotFetchTheIssuerFromTheAddressInTheCertificate()
    {
        await using var probe = new TlsAiaProbe(Host);
        var chains = new List<int>();
        using var client = new InfrastructureClients.ExternalSmtpClient { Timeout = 20_000, ServerCertificateValidationCallback = Reaching(chains) };

        var chain = await HandshakeAsync(chains, async () =>
            await client.ConnectAsync(await probe.ConnectPipeAsync(), Host, 465, SecureSocketOptions.SslOnConnect, Timeout()));

        Assert.Multiple(async () =>
        {
            Assert.That(await RequestsOfTheClientAsync(probe), Is.Empty);
            Assert.That(chain, Is.EqualTo(1));
        });
    }

    // The API sends through the wrapper: the way to a server an organizer named is the overload with the socket the guard's address was connected to.
    [Test]
    public async Task Smtp_SendingThroughAnOrganizersServer_DoesNotFetchTheIssuerFromTheAddressInTheCertificate()
    {
        await using var probe = new TlsAiaProbe(Host);
        using var wrapper = new SmtpClientWrapper { Timeout = 20_000 };
        using var socket = await probe.ConnectSocketAsync();

        // The wrapper makes its client in the connect and hides it: the check is the stock callback refusing the root nobody trusts and what the listener saw.
        await Assert.ThrowsAsync<SslHandshakeException>(async () =>
            await wrapper.ConnectAsync(socket, Host, 465, SecureSocketOptions.SslOnConnect, Timeout()));

        Assert.Multiple(async () =>
        {
            Assert.That(ClientOf(wrapper), Is.InstanceOf<InfrastructureClients.ExternalSmtpClient>());
            Assert.That(await RequestsOfTheClientAsync(probe), Is.Empty);
        });
    }

    [Test]
    public async Task Smtp_TheServerOfTheInstance_KeepsTheStockClient()
    {
        // The SMTP server of the instance (the connect by host and port) is not one an organizer named: it keeps the stock check of the client.
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var closedPort = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var wrapper = new SmtpClientWrapper { Timeout = 20_000 };

        await Assert.CatchAsync(async () => await wrapper.ConnectAsync("127.0.0.1", closedPort, SecureSocketOptions.StartTls, Timeout()));

        Assert.That(ClientOf(wrapper).GetType(), Is.EqualTo(typeof(SmtpClient)));
    }
}
