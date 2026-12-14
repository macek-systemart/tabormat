using DnsClient;
using DnsClient.Protocol;
using MimeKit.Cryptography;
using Moq;
using Tabormat.Infrastructure.Services.SenderVerification;

namespace Tabormat.Tests.Infrastructure;

/// <summary>
/// The DnsClient resolver that DKIM and DMARC ask: what a DNS answer turns into (record, no such name, nothing there, failure)
/// and what is cached. DnsClient is mocked at its query interface, no network.
/// </summary>
[TestFixture]
public class DnsClientTxtResolverTests
{
    private Mock<IDnsQuery> _client = null!;
    private DnsClientTxtResolver _resolver = null!;

    [SetUp]
    public void SetUp()
    {
        _client = new Mock<IDnsQuery>();
        _resolver = new DnsClientTxtResolver(_client.Object, TimeSpan.FromMinutes(5));
    }

    [TearDown]
    public void TearDown() => _resolver.Dispose();

    private static IDnsQueryResponse Answer(DnsHeaderResponseCode code, params string[][] txtRecords)
    {
        // The low four bits of the flags are the response code.
        var header = new DnsResponseHeader(1, (ushort)(0x8180 | (ushort)code), 1, txtRecords.Length, 0, 0);
        var answers = txtRecords
            .Select(parts => (DnsResourceRecord)new TxtRecord(new ResourceRecordInfo("key.example.test.", ResourceRecordType.TXT, QueryClass.IN, 300, 0), parts, parts))
            .ToList();
        var response = new Mock<IDnsQueryResponse>();
        response.Setup(r => r.HasError).Returns(code != DnsHeaderResponseCode.NoError);
        response.Setup(r => r.Header).Returns(header);
        response.Setup(r => r.Answers).Returns(answers);
        return response.Object;
    }

    private void Replies(IDnsQueryResponse response) =>
        _client.Setup(c => c.QueryAsync(It.IsAny<string>(), QueryType.TXT, QueryClass.IN, It.IsAny<CancellationToken>()))
            .ReturnsAsync(response);

    [Test]
    public async Task Records_AreJoinedPerRecord_NotAcrossRecords()
    {
        // A key longer than 255 characters is one TXT record of several character-strings that belong together.
        Replies(Answer(DnsHeaderResponseCode.NoError, ["v=DKIM1; k=rsa; ", "p=AAAA"], ["unrelated"]));

        var response = await _resolver.QueryTxtAsync("s1._domainkey.example.test");

        Assert.Multiple(() =>
        {
            Assert.That(response.Status, Is.EqualTo(DnsQueryStatus.Success));
            Assert.That(response.Records, Is.EqualTo(new[] { "v=DKIM1; k=rsa; p=AAAA", "unrelated" }));
        });
    }

    // "The name exists, but has no TXT record" is not "the name does not exist": DMARC walks up to the parent domain only for the latter.
    [Test]
    public async Task NameWithoutTxtRecord_IsSuccessWithNoRecords()
    {
        Replies(Answer(DnsHeaderResponseCode.NoError));

        var response = await _resolver.QueryTxtAsync("_dmarc.example.test");

        Assert.Multiple(() =>
        {
            Assert.That(response.Status, Is.EqualTo(DnsQueryStatus.Success));
            Assert.That(response.Records, Is.Empty);
        });
    }

    [Test]
    public async Task NonExistentDomain_IsNonExistentDomain()
    {
        Replies(Answer(DnsHeaderResponseCode.NotExistentDomain));

        var response = await _resolver.QueryTxtAsync("_dmarc.example.test");

        Assert.That(response.Status, Is.EqualTo(DnsQueryStatus.NonExistentDomain));
    }

    [TestCase(DnsHeaderResponseCode.ServerFailure)]
    [TestCase(DnsHeaderResponseCode.Refused)]
    [TestCase(DnsHeaderResponseCode.FormatError)]
    public async Task OtherDnsError_IsATemporaryFailure(DnsHeaderResponseCode code)
    {
        Replies(Answer(code));

        var response = await _resolver.QueryTxtAsync("_dmarc.example.test");

        Assert.That(response.Status, Is.EqualTo(DnsQueryStatus.TemporaryFailure));
    }

    [Test]
    public async Task TimeoutOrUnreachableServer_IsATemporaryFailure()
    {
        _client.Setup(c => c.QueryAsync(It.IsAny<string>(), QueryType.TXT, QueryClass.IN, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DnsResponseException(DnsResponseCode.ConnectionTimeout, "timed out"));

        var response = await _resolver.QueryTxtAsync("_dmarc.example.test");

        Assert.That(response.Status, Is.EqualTo(DnsQueryStatus.TemporaryFailure));
    }

    // A name that DNS cannot even carry (the selector and domain come out of a message header): it has no record.
    [Test]
    public async Task NameThatCannotBeQueried_IsNonExistentDomain()
    {
        _client.Setup(c => c.QueryAsync(It.IsAny<string>(), QueryType.TXT, QueryClass.IN, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ArgumentException("label too long"));

        var response = await _resolver.QueryTxtAsync(new string('a', 64) + "._domainkey.example.test");

        Assert.That(response.Status, Is.EqualTo(DnsQueryStatus.NonExistentDomain));
    }

    [Test]
    public async Task Cancelled_KeepsItsOwnException()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        _client.Setup(c => c.QueryAsync(It.IsAny<string>(), QueryType.TXT, QueryClass.IN, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException(cts.Token));

        await Assert.CatchAsync<OperationCanceledException>(() => _resolver.QueryTxtAsync("_dmarc.example.test", cts.Token));
    }

    // The same names come back for every message of a sender; a minute of them are answered from memory, whatever the spelling.
    [Test]
    public async Task DefinitiveAnswers_AreCached_PerNameWithoutCaseAndTrailingDot()
    {
        Replies(Answer(DnsHeaderResponseCode.NoError, ["v=DMARC1; p=none"]));

        var first = await _resolver.QueryTxtAsync("_dmarc.example.test");
        var second = await _resolver.QueryTxtAsync("_DMARC.Example.Test.");

        Assert.Multiple(() =>
        {
            Assert.That(second, Is.SameAs(first));
            _client.Verify(c => c.QueryAsync(It.IsAny<string>(), QueryType.TXT, QueryClass.IN, It.IsAny<CancellationToken>()), Times.Once);
        });
    }

    [Test]
    public async Task NonExistentDomain_IsCached_TooBecauseThatIsTheCommonAnswer()
    {
        Replies(Answer(DnsHeaderResponseCode.NotExistentDomain));

        await _resolver.QueryTxtAsync("_dmarc.example.test");
        await _resolver.QueryTxtAsync("_dmarc.example.test");

        _client.Verify(c => c.QueryAsync(It.IsAny<string>(), QueryType.TXT, QueryClass.IN, It.IsAny<CancellationToken>()), Times.Once);
    }

    // A failure must not stick: the next message asks again.
    [Test]
    public async Task Failure_IsNeverCached()
    {
        Replies(Answer(DnsHeaderResponseCode.ServerFailure));

        await _resolver.QueryTxtAsync("_dmarc.example.test");
        Replies(Answer(DnsHeaderResponseCode.NoError, ["v=DMARC1; p=none"]));
        var recovered = await _resolver.QueryTxtAsync("_dmarc.example.test");

        Assert.That(recovered.Records, Is.EqualTo(new[] { "v=DMARC1; p=none" }));
    }

    // The cache is bounded: the names come out of messages, so anybody can make the resolver ask for any number of them.
    [Test]
    public async Task Cache_IsBounded()
    {
        Replies(Answer(DnsHeaderResponseCode.NotExistentDomain));

        for (var i = 0; i < 1500; i++)
        {
            await _resolver.QueryTxtAsync($"s{i}._domainkey.example.test");
        }
        var asked = _client.Invocations.Count;
        for (var i = 0; i < 1500; i++)
        {
            await _resolver.QueryTxtAsync($"s{i}._domainkey.example.test");
        }

        // Some of the second round had to be asked again, none of it grew the cache past its limit (a cache that kept
        // everything would answer all 1500 from memory).
        Assert.That(_client.Invocations.Count, Is.GreaterThan(asked));
    }

    [Test]
    public void SyncQuery_MapsTheSameWay()
    {
        _client.Setup(c => c.Query("_dmarc.example.test", QueryType.TXT, QueryClass.IN))
            .Returns(Answer(DnsHeaderResponseCode.NoError, ["v=DMARC1; p=reject"]));

        var response = _resolver.QueryTxt("_dmarc.example.test");

        Assert.That(response.Records, Is.EqualTo(new[] { "v=DMARC1; p=reject" }));
    }

    [Test]
    public void Create_BuildsFromTheSettings()
    {
        Assert.Multiple(() =>
        {
            Assert.DoesNotThrow(() => DnsClientTxtResolver.Create(new Tabormat.Application.Settings.MailVerificationSettings()).Dispose());
            Assert.DoesNotThrow(() => DnsClientTxtResolver.Create(
                new Tabormat.Application.Settings.MailVerificationSettings { DnsServers = ["192.0.2.53"] }).Dispose());
        });
    }
}
