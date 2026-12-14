using Microsoft.Extensions.Options;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.MailboxPolling;
using Tabormat.Shared;
using Tabormat.Shared.Enums;
using Tabormat.Tests.MailSecurity;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Infrastructure.MailboxPolling;

/// <summary>
/// The guard against the platform's own network in front of the organizers' mailboxes (E5, D-100): the real guard as production runs it, a resolver that
/// answers what a malicious name would, and the real connector. A host the guard refuses is never connected to, so the test is a unit test: nothing listens.
/// </summary>
[TestFixture]
public class MailboxConnectorHostPolicyTests
{
    private FakeMailHostResolver _resolver = null!;
    private MailKitMailboxConnector _connector = null!;
    private MailKitMailboxTester _tester = null!;

    [SetUp]
    public void SetUp()
    {
        _resolver = new FakeMailHostResolver();
        var policy = new ExternalMailHostPolicy(_resolver, Options.Create(new MailSecuritySettings()));
        var settings = Options.Create(new MailboxPollingSettings());
        _connector = new MailKitMailboxConnector(policy, settings);
        _tester = new MailKitMailboxTester(_connector, settings, new RecordingLogger<MailKitMailboxTester>());
    }

    private static MailboxConnection Connection(MailboxProtocol protocol, string host, int port) =>
        new(protocol, host, port, OwnSmtpSecurity.SslOnConnect, "tabor", "secret", "INBOX");

    private static async Task<MailHostRejection> ReasonOfAsync(Func<Task> action)
    {
        var failure = await Assert.ThrowsAsync<MailHostNotAllowedException>(() => action());
        return failure!.Reason;
    }

    [TestCase("10.0.0.5")]
    [TestCase("192.168.1.20")]
    [TestCase("172.16.0.9")]
    [TestCase("127.0.0.1")]
    [TestCase("169.254.169.254")]
    [TestCase("100.64.0.1")]
    [TestCase("::1")]
    [TestCase("fd00::1")]
    [TestCase("::ffff:10.0.0.5")]
    public async Task AnImapHost_ThatIsAPrivateAddress_IsNeverConnectedTo(string address)
    {
        _resolver.Answer("imap.victim.example", address);

        var byName = await ReasonOfAsync(() => _connector.OpenImapAsync(Connection(MailboxProtocol.Imap, "imap.victim.example", 993), CancellationToken.None));
        var byLiteral = await ReasonOfAsync(() => _connector.OpenImapAsync(Connection(MailboxProtocol.Imap, address, 993), CancellationToken.None));

        Assert.Multiple(() =>
        {
            Assert.That(byName, Is.EqualTo(MailHostRejection.AddressNotAllowed));
            Assert.That(byLiteral, Is.EqualTo(MailHostRejection.AddressNotAllowed), "the same for an IP literal");
        });
    }

    [TestCase("10.0.0.5")]
    [TestCase("127.0.0.1")]
    [TestCase("169.254.169.254")]
    public async Task APop3Host_ThatIsAPrivateAddress_IsNeverConnectedTo(string address)
    {
        _resolver.Answer("pop.victim.example", address);

        Assert.That(await ReasonOfAsync(() => _connector.OpenPop3Async(Connection(MailboxProtocol.Pop3, "pop.victim.example", 995), CancellationToken.None)), Is.EqualTo(MailHostRejection.AddressNotAllowed));
    }

    // One forbidden address refuses the whole name: it cannot hide an internal address among public ones.
    [Test]
    public async Task AName_ThatAlsoResolvesToAnInternalAddress_IsRefused()
    {
        _resolver.Answer("imap.victim.example", "93.184.216.34", "10.0.0.5");

        Assert.That(await ReasonOfAsync(() => _connector.OpenImapAsync(Connection(MailboxProtocol.Imap, "imap.victim.example", 993), CancellationToken.None)), Is.EqualTo(MailHostRejection.AddressNotAllowed));
    }

    [TestCase("mailpit")]
    [TestCase("postgres")]
    [TestCase("rabbitmq.internal")]
    [TestCase("db.local")]
    public async Task AnInternalName_IsRefusedBeforeAnyDnsQuery(string host)
    {
        Assert.That(await ReasonOfAsync(() => _connector.OpenImapAsync(Connection(MailboxProtocol.Imap, host, 993), CancellationToken.None)), Is.EqualTo(MailHostRejection.InternalHostName));
        Assert.That(_resolver.Asked, Is.Empty);
    }

    [TestCase(MailboxProtocol.Imap, 25)]
    [TestCase(MailboxProtocol.Imap, 587)]
    [TestCase(MailboxProtocol.Imap, 995)]
    [TestCase(MailboxProtocol.Imap, 5432)]
    [TestCase(MailboxProtocol.Pop3, 993)]
    [TestCase(MailboxProtocol.Pop3, 143)]
    [TestCase(MailboxProtocol.Pop3, 6379)]
    public async Task APortThatIsNotOfTheProtocol_IsRefused_ForNoPublicHostEither(MailboxProtocol protocol, int port)
    {
        _resolver.Answer("mail.example.org", "93.184.216.34");
        var connection = Connection(protocol, "mail.example.org", port);

        var reason = await ReasonOfAsync(async () =>
        {
            if (protocol == MailboxProtocol.Imap)
            {
                await _connector.OpenImapAsync(connection, CancellationToken.None);
            }
            else
            {
                await _connector.OpenPop3Async(connection, CancellationToken.None);
            }
        });

        Assert.That(reason, Is.EqualTo(MailHostRejection.PortNotAllowed));
    }

    [Test]
    public async Task ANameThatDoesNotResolve_IsRefused()
    {
        Assert.That(await ReasonOfAsync(() => _connector.OpenImapAsync(Connection(MailboxProtocol.Imap, "nowhere.example.org", 993), CancellationToken.None)), Is.EqualTo(MailHostRejection.NotResolvable));
    }

    // The test of a mailbox goes through the same connector, so what the guard refuses fails the test with its own category and nothing of the answer.
    [Test]
    public async Task TheTest_OfAHostTheGuardRefuses_FailsWithTheCategory()
    {
        _resolver.Answer("imap.victim.example", "10.0.0.5");

        var imap = await _tester.TestAsync(Connection(MailboxProtocol.Imap, "imap.victim.example", 993), includeBaseline: true);
        var pop3 = await _tester.TestAsync(Connection(MailboxProtocol.Pop3, "imap.victim.example", 995), includeBaseline: false);

        Assert.Multiple(() =>
        {
            Assert.That(imap, Is.EqualTo(MailboxTestResult.Failed(MailboxFailureCategories.HostNotAllowed)));
            Assert.That(pop3, Is.EqualTo(MailboxTestResult.Failed(MailboxFailureCategories.HostNotAllowed)));
        });
    }
}
