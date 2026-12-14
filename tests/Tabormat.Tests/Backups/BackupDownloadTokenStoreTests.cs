using Microsoft.Extensions.Time.Testing;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Infrastructure.Backups;

namespace Tabormat.Tests.Backups;

/// <summary>
/// The one-time links to download a backup (<see cref="BackupDownloadTokenStore"/>): a link opens once, only within five minutes, only what it was issued
/// for, and a user holds at most three live links (a new one pushes the oldest out, the links of another user stay).
/// </summary>
[TestFixture]
public class BackupDownloadTokenStoreTests
{
    private static readonly Guid Owner = Guid.NewGuid();
    private FakeTimeProvider _time = null!;
    private BackupDownloadTokenStore _store = null!;

    [SetUp]
    public void SetUp()
    {
        _time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));
        _store = new BackupDownloadTokenStore(_time);
    }

    [Test]
    public void ALink_OpensWhatItWasIssuedFor_Once()
    {
        var grant = new BackupDownloadGrant(Owner, "pre-migration-20261212T101500Z-20261211180525_Initial.dump");
        var (token, expiresAt) = _store.Issue(grant);

        var first = _store.Consume(token);
        var second = _store.Consume(token);

        Assert.Multiple(() =>
        {
            Assert.That(token, Does.StartWith(BackupDownloadTokenStore.Prefix));
            Assert.That(token, Has.Length.EqualTo(BackupDownloadTokenStore.Prefix.Length + OAuthTokens.SecretLength), "256 random bits in base64url");
            Assert.That(expiresAt, Is.EqualTo(_time.GetUtcNow().UtcDateTime + BackupDownloadTokenStore.Lifetime));
            Assert.That(first, Is.EqualTo(grant));
            Assert.That(second, Is.Null, "a used link opens nothing");
        });
    }

    // A download that sent nothing (another backup in progress) gives its link back: it opens once more, until its original expiry, and only a used link
    // comes back (a token that never opened, or one given back twice, opens nothing more).
    [Test]
    public void AUsedLink_GivenBack_OpensOnceMore_UntilItsOriginalExpiry()
    {
        var grant = new BackupDownloadGrant(Owner, null);
        var (token, _) = _store.Issue(grant);
        var (expiring, _) = _store.Issue(grant);
        var (unused, _) = _store.Issue(grant);

        _store.Consume(token);
        _store.Return(token);
        _store.Return(token);
        var again = _store.Consume(token);
        var twice = _store.Consume(token);
        _store.Return(unused);
        var unusedOpens = _store.Consume(unused);
        var unusedAgain = _store.Consume(unused);

        _store.Consume(expiring);
        _time.Advance(BackupDownloadTokenStore.Lifetime);
        _store.Return(expiring);
        var expired = _store.Consume(expiring);

        Assert.Multiple(() =>
        {
            Assert.That(again, Is.EqualTo(grant), "a link given back opens again");
            Assert.That(twice, Is.Null, "and once only: giving it back twice opened it once");
            Assert.That(unusedOpens, Is.EqualTo(grant), "giving back a live link changes nothing");
            Assert.That(unusedAgain, Is.Null);
            Assert.That(expired, Is.Null, "a link given back after its expiry opens nothing");
        });
    }

    [Test]
    public void ALink_LivesFiveMinutes()
    {
        var (lasts, _) = _store.Issue(new BackupDownloadGrant(Owner, null));
        var (expires, _) = _store.Issue(new BackupDownloadGrant(Owner, null));

        _time.Advance(BackupDownloadTokenStore.Lifetime - TimeSpan.FromSeconds(1));
        var justInTime = _store.Consume(lasts);
        _time.Advance(TimeSpan.FromSeconds(1));
        var tooLate = _store.Consume(expires);

        Assert.Multiple(() =>
        {
            Assert.That(justInTime, Is.Not.Null, "a second before the end it still opens");
            Assert.That(tooLate, Is.Null, "after five minutes it opens nothing");
        });
    }

    [Test]
    public void AUser_HoldsAtMostThreeLiveLinks_TheOldestGoes_AnotherUserKeepsHis()
    {
        var other = _store.Issue(new BackupDownloadGrant(Guid.NewGuid(), null)).Token;
        var tokens = new List<string>();
        for (var i = 0; i < BackupDownloadTokenStore.MaxLivePerUser + 1; i++)
        {
            tokens.Add(_store.Issue(new BackupDownloadGrant(Owner, null)).Token);
            _time.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.Multiple(() =>
        {
            Assert.That(_store.Consume(tokens[0]), Is.Null, "the oldest of the four was pushed out");
            Assert.That(tokens.Skip(1).Select(_store.Consume), Is.All.Not.Null, "the three newest live");
            Assert.That(_store.Consume(other), Is.Not.Null, "the link of another user stays");
        });
    }

    private static IEnumerable<TestCaseData> TokensNeverIssued()
    {
        var body = new string('A', OAuthTokens.SecretLength);
        yield return new TestCaseData(new object?[] { null }).SetName("Null");
        yield return new TestCaseData("").SetName("Empty");
        yield return new TestCaseData("tmatb_short").SetName("TooShort");
        yield return new TestCaseData(OAuthTokens.LinkPrefix + body).SetName("AnotherKindOfToken");
        yield return new TestCaseData(BackupDownloadTokenStore.Prefix + body).SetName("TheRightShape_ButNeverIssued");
        yield return new TestCaseData(BackupDownloadTokenStore.Prefix + body[..^2] + "+/").SetName("NotBase64Url");
    }

    [TestCaseSource(nameof(TokensNeverIssued))]
    public void ATokenThatWasNotIssued_OpensNothing(string? token)
    {
        _store.Issue(new BackupDownloadGrant(Owner, null));

        Assert.That(_store.Consume(token), Is.Null);
    }
}
