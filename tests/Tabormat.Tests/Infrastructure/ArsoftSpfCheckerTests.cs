using System.Net;
using ARSoft.Tools.Net;
using ARSoft.Tools.Net.Dns;
using MimeKit.Cryptography;
using Tabormat.Infrastructure.Services.SenderVerification;
using ArsoftDnsResolver = ARSoft.Tools.Net.Dns.IDnsResolver;

namespace Tabormat.Tests.Infrastructure;

/// <summary>
/// SPF through the real ARSoft <c>check_host</c> over a fake DNS (its resolver is injected): what the library decides for a record
/// and how that maps to MimeKit's statuses. No network.
/// </summary>
[TestFixture]
public class ArsoftSpfCheckerTests
{
    private static readonly IPAddress Allowed = IPAddress.Parse("192.0.2.10");
    private static readonly IPAddress Stranger = IPAddress.Parse("198.51.100.7");

    private static ArsoftSpfChecker CheckerFor(FakeZone zone) => new(zone);

    private static Task<SpfCheckResult> CheckAsync(ArsoftSpfChecker checker, IPAddress ip, string domain = "example.test") =>
        checker.CheckAsync(ip, "mail.example.test", domain, $"bounce@{domain}", CancellationToken.None);

    [TestCase("v=spf1 ip4:192.0.2.10 -all", "192.0.2.10", SpfStatus.Pass)]
    [TestCase("v=spf1 ip4:192.0.2.0/24 -all", "192.0.2.99", SpfStatus.Pass)]
    [TestCase("v=spf1 ip4:192.0.2.10 -all", "198.51.100.7", SpfStatus.Fail)]
    [TestCase("v=spf1 ip4:192.0.2.10 ~all", "198.51.100.7", SpfStatus.SoftFail)]
    [TestCase("v=spf1 ip4:192.0.2.10 ?all", "198.51.100.7", SpfStatus.Neutral)]
    [TestCase("v=spf1 ip4:192.0.2.10", "198.51.100.7", SpfStatus.Neutral)]
    [TestCase("v=spf1 ip4:not-an-address -all", "192.0.2.10", SpfStatus.PermError)]
    [TestCase("v=spf1 frobnicate:example.test -all", "192.0.2.10", SpfStatus.PermError)]
    public async Task Record_MapsToTheMimeKitStatus(string record, string client, SpfStatus expected)
    {
        var result = await CheckAsync(CheckerFor(new FakeZone().Txt("example.test", record)), IPAddress.Parse(client));

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(expected));
            Assert.That(result.Domain, Is.EqualTo("example.test"));
        });
    }

    // A domain that publishes nothing (or only other TXT records) has no SPF policy.
    [TestCase(null)]
    [TestCase("google-site-verification=abc")]
    public async Task NoSpfRecord_IsNone(string? otherRecord)
    {
        var zone = new FakeZone();
        if (otherRecord is not null)
        {
            zone.Txt("example.test", otherRecord);
        }

        var result = await CheckAsync(CheckerFor(zone), Allowed);

        Assert.That(result.Status, Is.EqualTo(SpfStatus.None));
    }

    // include: follows the chain through DNS, like a bulk mailer's record that the domain includes.
    [Test]
    public async Task Include_FollowsTheRecordOfTheIncludedDomain()
    {
        var zone = new FakeZone()
            .Txt("example.test", "v=spf1 include:_spf.mailer.test -all")
            .Txt("_spf.mailer.test", "v=spf1 ip4:192.0.2.10 -all");

        var allowed = await CheckAsync(CheckerFor(zone), Allowed);
        var stranger = await CheckAsync(CheckerFor(zone), Stranger);

        Assert.That((allowed.Status, stranger.Status), Is.EqualTo((SpfStatus.Pass, SpfStatus.Fail)));
    }

    // The resolver gave no answer (a server failure): the check is a temporary error, not a verdict on the domain.
    [Test]
    public async Task ResolverFailure_IsTempError()
    {
        var result = await CheckAsync(CheckerFor(new FakeZone { Failing = true }), Allowed);

        Assert.That(result.Status, Is.EqualTo(SpfStatus.TempError));
    }

    // RFC 7208 §4.3: a name that cannot be a domain is "none" and is not looked up at all.
    [TestCase("[192.0.2.1]")]
    [TestCase("not a domain")]
    [TestCase("")]
    [TestCase("localhost")]
    [TestCase("a..example.test")]
    public async Task MalformedDomain_IsNone_WithoutLookup(string domain)
    {
        var zone = new FakeZone();

        var result = await CheckAsync(CheckerFor(zone), Allowed, domain);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(SpfStatus.None));
            Assert.That(zone.Lookups, Is.Empty);
        });
    }

    [Test]
    public async Task Cancelled_Throws()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var checker = CheckerFor(new FakeZone().Txt("example.test", "v=spf1 -all"));

        await Assert.CatchAsync<OperationCanceledException>(() => checker.CheckAsync(Allowed, null, "example.test", "a@example.test", cts.Token));
    }

    [Test]
    public void Map_CoversEveryQualifier()
    {
        Assert.Multiple(() =>
        {
            foreach (var (qualifier, expected) in new[]
            {
                (ARSoft.Tools.Net.Spf.SpfQualifier.Pass, SpfStatus.Pass),
                (ARSoft.Tools.Net.Spf.SpfQualifier.Fail, SpfStatus.Fail),
                (ARSoft.Tools.Net.Spf.SpfQualifier.SoftFail, SpfStatus.SoftFail),
                (ARSoft.Tools.Net.Spf.SpfQualifier.Neutral, SpfStatus.Neutral),
                (ARSoft.Tools.Net.Spf.SpfQualifier.None, SpfStatus.None),
                (ARSoft.Tools.Net.Spf.SpfQualifier.TempError, SpfStatus.TempError),
                (ARSoft.Tools.Net.Spf.SpfQualifier.PermError, SpfStatus.PermError),
            })
            {
                Assert.That(ArsoftSpfChecker.Map(qualifier), Is.EqualTo(expected), qualifier.ToString());
            }
        });
    }

    // The production checker is built from the settings; configured servers are used as given, none configured means the system ones.
    [Test]
    public void Create_BuildsFromTheSettings()
    {
        Assert.Multiple(() =>
        {
            Assert.DoesNotThrow(() => ArsoftSpfChecker.Create(new Tabormat.Application.Settings.MailVerificationSettings()).Dispose());
            Assert.DoesNotThrow(() => ArsoftSpfChecker.Create(
                new Tabormat.Application.Settings.MailVerificationSettings { DnsServers = ["192.0.2.53", "2001:db8::53"] }).Dispose());
        });
    }

    /// <summary>A zone of TXT records answering ARSoft's resolver; everything else does not exist.</summary>
    private sealed class FakeZone : ArsoftDnsResolver
    {
        private readonly Dictionary<string, List<DnsRecordBase>> _txt = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Every lookup fails.</summary>
        public bool Failing { get; init; }

        public List<(string Name, RecordType Type)> Lookups { get; } = [];

        public FakeZone Txt(string name, string text)
        {
            if (!_txt.TryGetValue(name, out var records))
            {
                _txt[name] = records = [];
            }

            records.Add(new TxtRecord(DomainName.Parse(name), 300, text));
            return this;
        }

        public List<T> Resolve<T>(DomainName name, RecordType recordType = RecordType.A, RecordClass recordClass = RecordClass.INet)
            where T : DnsRecordBase
        {
            Lookups.Add((name.ToString().TrimEnd('.'), recordType));
            if (Failing)
            {
                // What ARSoft's own resolver does when the DNS server is unreachable; the validator turns it into a temporary error.
                throw new InvalidOperationException("DNS request failed");
            }

            return recordType == RecordType.Txt && _txt.TryGetValue(name.ToString().TrimEnd('.'), out var records)
                ? [.. records.OfType<T>()]
                : [];
        }

        public Task<List<T>> ResolveAsync<T>(
            DomainName name, RecordType recordType = RecordType.A, RecordClass recordClass = RecordClass.INet, CancellationToken token = default)
            where T : DnsRecordBase
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(Resolve<T>(name, recordType, recordClass));
        }

        public void ClearCache()
        {
        }

        public void Dispose()
        {
        }
    }
}
