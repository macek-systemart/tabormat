using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.OAuth;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.OAuth;

/// <summary>
/// The table of OAuth clients (D-108, D-112): registration is anonymous (a dynamic registration, a metadata document at an https address), so a client row costs
/// an attacker nothing to create. A new client is charged to the budget of its network (a refresh of a document is limited per client instead), the table stops
/// growing at <see cref="McpSettings.MaxClients"/>, and at the cap a new client takes the place of the oldest client nobody has consented to instead of bouncing off. The Postgres-only parts (a lost race on the unique
/// key, the cleanup, the update of a refreshed document) are in the integration tests.
/// </summary>
[TestFixture]
public class OAuthClientRegistryTests
{
    private const string Redirect = "https://claude.ai/api/mcp/auth_callback";
    private const string Url = "https://app.example.com/oauth/client.json";

    private static readonly IPAddress Network = IPAddress.Parse("198.51.100.7");

    private InMemoryDb _db = null!;
    private Mock<IClientMetadataFetcher> _fetcher = null!;
    private FakeTimeProvider _time = null!;
    private ClientMetadataRefreshes _refreshes = null!;

    [SetUp]
    public void SetUp()
    {
        _db = new InMemoryDb();
        _fetcher = new Mock<IClientMetadataFetcher>();
        _time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
        _refreshes = new ClientMetadataRefreshes(_fetcher.Object, _time);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private OAuthClientRegistry Registry(int maxClients = 5, int newClientsPerHour = 1000) => Registry(new McpSettings { MaxClients = maxClients, NewClientsPerNetworkPerHour = newClientsPerHour });

    private OAuthClientRegistry Registry(McpSettings settings)
    {
        var budget = new OAuthNetworkBudget(_time, new McpTrustedNetworks(Options.Create(settings)));
        return new(_db.NewContext(), _fetcher.Object, _refreshes, budget, _time, Options.Create(settings), NullLogger<OAuthClientRegistry>.Instance);
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    private static OAuthClient Client(string id, DateTime createdAt, DateTime? lastUsedAt = null, OAuthClientSource source = OAuthClientSource.Dcr, DateTime? fetchedAt = null) => new()
    {
        ClientId = id,
        Source = source,
        Name = id,
        RedirectUris = [Redirect],
        CreatedAt = createdAt,
        LastUsedAt = lastUsedAt,
        MetadataFetchedAt = fetchedAt,
    };

    private static McpGrant GrantOf(string clientId, DateTime now) => new()
    {
        Id = Guid.NewGuid(), UserId = Guid.NewGuid(), ClientId = clientId, Scopes = "tabormat.read", Role = UserRole.Organizer, SecurityStamp = Guid.NewGuid(), CreatedAt = now,
    };

    /// <summary>Clients with a grant each: somebody consented to them, so none of them can make room for another.</summary>
    private Task SeedConnectedClientsAsync(int count) => _db.SeedAsync(
        [.. Enumerable.Range(1, count).SelectMany(i => new object[] { Client($"dcr_seed{i}", Now.AddDays(-1)), GrantOf($"dcr_seed{i}", Now) })]);

    private async Task<List<string>> ClientIdsAsync() => await _db.ReadAsync(async db => await Task.FromResult(db.OAuthClients.Select(c => c.ClientId).OrderBy(id => id).ToList()));

    // --- registration -------------------------------------------------------------------------------------------------------

    [Test]
    public async Task Register_BelowTheCap_StoresACleanedPublicClient()
    {
        var registration = await Registry().RegisterAsync("  My‮ assistant  ", "https://example.com/home", [Redirect, Redirect], Network, default);

        Assert.That(registration.Status, Is.EqualTo(ClientLookupStatus.Found));
        var client = registration.Client!;
        Assert.That(client.ClientId, Does.StartWith("dcr_"));
        Assert.That(client.Source, Is.EqualTo(OAuthClientSource.Dcr));
        Assert.That(client.Name, Is.EqualTo("My assistant"));
        Assert.That(client.RedirectUris, Is.EqualTo(new[] { Redirect }), "duplicates are dropped");
        Assert.That(client.CreatedAt, Is.EqualTo(Now));
        Assert.That(client.LastUsedAt, Is.Null);
        using var check = _db.NewContext();
        Assert.That(check.OAuthClients.Count(c => c.ClientId == client.ClientId), Is.EqualTo(1));
    }

    [Test]
    public async Task Register_AtTheCapWithEveryClientConnected_IsRefused_AndStoresNothing()
    {
        await SeedConnectedClientsAsync(3);

        var registration = await Registry(maxClients: 3).RegisterAsync("one more", null, [Redirect], Network, default);

        Assert.That(registration.Status, Is.EqualTo(ClientLookupStatus.CapacityReached));
        Assert.That(registration.Client, Is.Null);
        using var check = _db.NewContext();
        Assert.That(check.OAuthClients.Count(), Is.EqualTo(3));
    }

    [Test]
    public async Task Register_OneBelowTheCap_IsTheLastOneAccepted()
    {
        await SeedConnectedClientsAsync(2);

        Assert.That((await Registry(maxClients: 3).RegisterAsync("last", null, [Redirect], Network, default)).Status, Is.EqualTo(ClientLookupStatus.Found));
        Assert.That((await Registry(maxClients: 3).RegisterAsync("too many", null, [Redirect], Network, default)).Status, Is.EqualTo(ClientLookupStatus.CapacityReached));
    }

    // --- making room ---------------------------------------------------------------------------------------------------------

    [Test]
    public async Task Register_AtTheCap_TakesThePlaceOfTheOldestClientNobodyUsed_ThenOfTheOnesUsedOnceLongest()
    {
        var old = Now.AddDays(-2);
        await _db.SeedAsync(
            Client("dcr_never_old", old),
            Client("dcr_never_new", old.AddHours(5)),
            Client("dcr_used_long_ago", old.AddDays(-30), lastUsedAt: Now.AddDays(-20)),
            Client("dcr_used_recently", old.AddDays(-30), lastUsedAt: Now.AddDays(-1)));

        // The clients registered here are seconds old, so they are never the ones that make room: only the seeded ones can go.
        string[] seeded = ["dcr_never_old", "dcr_never_new", "dcr_used_long_ago", "dcr_used_recently"];
        var left = new List<string[]>();
        for (var i = 0; i < 4; i++)
        {
            Assert.That((await Registry(maxClients: 4).RegisterAsync($"new {i}", null, [Redirect], Network, default)).Status, Is.EqualTo(ClientLookupStatus.Found));
            left.Add([.. (await ClientIdsAsync()).Intersect(seeded).Order()]);
        }

        Assert.That(left[0], Is.EqualTo(new[] { "dcr_never_new", "dcr_used_long_ago", "dcr_used_recently" }), "a client nobody has ever used goes first, the oldest of them");
        Assert.That(left[1], Is.EqualTo(new[] { "dcr_used_long_ago", "dcr_used_recently" }), "then the other one nobody used, before any that was used once");
        Assert.That(left[2], Is.EqualTo(new[] { "dcr_used_recently" }), "then the one used once, the longest ago");
        Assert.That(left[3], Is.Empty);
        Assert.That(await ClientIdsAsync(), Has.Count.EqualTo(4), "the table never grew past its cap");
    }

    [Test]
    public async Task Register_AtTheCap_NeverRemovesAClientWithAGrant_AnOpenConsentRequest_OrOneThatIsOnlySecondsOld()
    {
        var old = Now.AddDays(-2);
        await _db.SeedAsync(
            Client("dcr_granted", old), GrantOf("dcr_granted", Now),
            Client("dcr_revoked_grant", old), new McpGrant
            {
                Id = Guid.NewGuid(), UserId = Guid.NewGuid(), ClientId = "dcr_revoked_grant", Scopes = "tabormat.read", Role = UserRole.Parent, SecurityStamp = Guid.NewGuid(),
                CreatedAt = Now, RevokedAt = Now, RevokedReason = "user",
            },
            Client("dcr_deciding", old),
            new OAuthAuthorizationRequest
            {
                Id = Guid.NewGuid(), IdHash = "h", ClientId = "dcr_deciding", RedirectUri = Redirect, CodeChallenge = new string('a', 43), Scopes = "tabormat.read",
                CreatedAt = Now, ExpiresAt = Now.AddMinutes(5),
            },
            Client("dcr_just_created", Now.AddSeconds(-5)));

        var registration = await Registry(maxClients: 4).RegisterAsync("new", null, [Redirect], Network, default);

        Assert.That(registration.Status, Is.EqualTo(ClientLookupStatus.CapacityReached), "every client in the table is somebody's, or being used this very moment");
        Assert.That(await ClientIdsAsync(), Has.Count.EqualTo(4));
    }

    [Test]
    public async Task Register_OverTheCap_RemovesAsManyAsTheTableIsOver()
    {
        var old = Now.AddDays(-2);
        await _db.SeedAsync([.. Enumerable.Range(1, 5).Select(i => Client($"dcr_old{i}", old.AddMinutes(i)))]);

        var registration = await Registry(maxClients: 3).RegisterAsync("new", null, [Redirect], Network, default);

        Assert.That(registration.Status, Is.EqualTo(ClientLookupStatus.Found));
        var left = await ClientIdsAsync();
        Assert.That(left, Has.Count.EqualTo(3), "five were there, the cap is three: three go, the new one comes");
        Assert.That(left, Does.Not.Contain("dcr_old1").And.Not.Contain("dcr_old2").And.Not.Contain("dcr_old3"));
    }

    // --- the budget of a network ---------------------------------------------------------------------------------------------

    [Test]
    public async Task Register_ChargesTheNetwork_AndRefusesAfterItsBudget_WithoutStoringAnything()
    {
        var registry = Registry(maxClients: 100, newClientsPerHour: 2);

        Assert.That((await registry.RegisterAsync("a", null, [Redirect], Network, default)).Status, Is.EqualTo(ClientLookupStatus.Found));
        Assert.That((await registry.RegisterAsync("b", null, [Redirect], Network, default)).Status, Is.EqualTo(ClientLookupStatus.Found));
        var refused = await registry.RegisterAsync("c", null, [Redirect], Network, default);
        var other = await registry.RegisterAsync("d", null, [Redirect], IPAddress.Parse("203.0.113.9"), default);

        Assert.That(refused.Status, Is.EqualTo(ClientLookupStatus.NetworkLimited));
        Assert.That(refused.RetryAfter, Is.GreaterThan(TimeSpan.Zero).And.LessThanOrEqualTo(TimeSpan.FromHours(1)));
        Assert.That(other.Status, Is.EqualTo(ClientLookupStatus.Found), "another network has its own budget");
        Assert.That(await ClientIdsAsync(), Has.Count.EqualTo(3));
    }

    [Test]
    public async Task Register_TheBudgetStartsAgainAfterAnHour()
    {
        var settings = new McpSettings { MaxClients = 100, NewClientsPerNetworkPerHour = 1 };
        var registry = Registry(settings);
        await registry.RegisterAsync("a", null, [Redirect], Network, default);
        Assert.That((await registry.RegisterAsync("b", null, [Redirect], Network, default)).Status, Is.EqualTo(ClientLookupStatus.NetworkLimited));

        _time.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));

        Assert.That((await registry.RegisterAsync("c", null, [Redirect], Network, default)).Status, Is.EqualTo(ClientLookupStatus.Found));
    }

    [Test]
    public async Task Register_ANetworkOfAVendorGetsTheMultipleOfTheBudget()
    {
        var registry = Registry(new McpSettings { MaxClients = 1000, NewClientsPerNetworkPerHour = 2, TrustedNetworks = ["198.51.100.0/24"], TrustedNetworkFactor = 5 });

        for (var i = 0; i < 10; i++)
        {
            Assert.That((await registry.RegisterAsync($"vendor {i}", null, [Redirect], Network, default)).Status, Is.EqualTo(ClientLookupStatus.Found), $"registration {i + 1}");
        }

        Assert.That((await registry.RegisterAsync("one more", null, [Redirect], Network, default)).Status, Is.EqualTo(ClientLookupStatus.NetworkLimited), "five times two");
        var stranger = IPAddress.Parse("203.0.113.9");
        await registry.RegisterAsync("x", null, [Redirect], stranger, default);
        await registry.RegisterAsync("y", null, [Redirect], stranger, default);
        Assert.That((await registry.RegisterAsync("z", null, [Redirect], stranger, default)).Status, Is.EqualTo(ClientLookupStatus.NetworkLimited), "an ordinary network gets the plain budget");
    }

    [Test]
    public async Task Find_AMetadataClientOfANetworkOverItsBudget_IsRefused_WithoutDownloadingAnything()
    {
        _fetcher.Setup(f => f.FetchAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string url, CancellationToken _) => ClientMetadataFetch.Fetched(new ClientMetadata(url, "Example", null, [Redirect])));
        var registry = Registry(maxClients: 100, newClientsPerHour: 1);

        Assert.That((await registry.FindAsync("https://one.example.com/client.json", Network, default)).Status, Is.EqualTo(ClientLookupStatus.Found));
        var refused = await registry.FindAsync("https://two.example.com/client.json", Network, default);

        Assert.That(refused.Status, Is.EqualTo(ClientLookupStatus.NetworkLimited));
        _fetcher.Verify(f => f.FetchAsync("https://two.example.com/client.json", It.IsAny<CancellationToken>()), Times.Never, "the network pays before the download, not after");
    }

    [Test]
    public async Task Find_AnAddressThatCannotBeAClientId_CostsNoBudget()
    {
        var registry = Registry(maxClients: 100, newClientsPerHour: 1);

        for (var i = 0; i < 5; i++)
        {
            Assert.That((await registry.FindAsync("https://127.0.0.1/client.json", Network, default)).Status, Is.EqualTo(ClientLookupStatus.Unknown));
        }

        _fetcher.Setup(f => f.FetchAsync(Url, It.IsAny<CancellationToken>())).ReturnsAsync(ClientMetadataFetch.Fetched(new ClientMetadata(Url, "Example", null, [Redirect])));
        Assert.That((await registry.FindAsync(Url, Network, default)).Status, Is.EqualTo(ClientLookupStatus.Found), "the one unit of the budget is still there");
    }

    // --- finding -------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task Find_AMetadataClientAtTheCapWithEveryClientConnected_IsRefused_WithoutDownloadingAnything()
    {
        await SeedConnectedClientsAsync(2);

        var lookup = await Registry(maxClients: 2).FindAsync("https://app.example.com/oauth/client.json", Network, default);

        Assert.That(lookup.Status, Is.EqualTo(ClientLookupStatus.CapacityReached));
        Assert.That(lookup.Client, Is.Null);
        _fetcher.Verify(f => f.FetchAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never, "a full table must not make the server fetch addresses for strangers");
    }

    [Test]
    public async Task Find_AnAddressThatCannotBeAClientId_CostsNeitherACountNorADownload()
    {
        await SeedConnectedClientsAsync(2);

        var lookup = await Registry(maxClients: 2).FindAsync("https://127.0.0.1/client.json", Network, default);

        Assert.That(lookup.Status, Is.EqualTo(ClientLookupStatus.Unknown), "the address is judged before the cap is");
        _fetcher.Verify(f => f.FetchAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Find_AnExistingClient_IsFoundEvenAtTheCap_AndCostsNoBudget()
    {
        await SeedConnectedClientsAsync(2);
        var registry = Registry(maxClients: 2, newClientsPerHour: 1);

        for (var i = 0; i < 3; i++)
        {
            var lookup = await registry.FindAsync("dcr_seed1", Network, default);
            Assert.That(lookup.Status, Is.EqualTo(ClientLookupStatus.Found));
            Assert.That(lookup.Client!.Name, Is.EqualTo("dcr_seed1"));
        }
    }

    [Test]
    public async Task Find_AMetadataClientBelowTheCap_IsFetchedOnceAndStored()
    {
        _fetcher.Setup(f => f.FetchAsync(Url, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ClientMetadataFetch.Fetched(new ClientMetadata(Url, "Example", "https://app.example.com", [Redirect])));
        var registry = Registry(maxClients: 5);

        var first = await registry.FindAsync(Url, Network, default);
        var second = await Registry(maxClients: 5).FindAsync(Url, Network, default);

        Assert.That(first.Status, Is.EqualTo(ClientLookupStatus.Found));
        Assert.That(first.Client!.Source, Is.EqualTo(OAuthClientSource.Cimd));
        Assert.That(first.Client.Name, Is.EqualTo("Example"));
        Assert.That(second.Status, Is.EqualTo(ClientLookupStatus.Found));
        _fetcher.Verify(f => f.FetchAsync(Url, It.IsAny<CancellationToken>()), Times.Once, "the stored copy serves the next 24 hours");
    }

    [TestCase(ClientMetadataFailure.Unavailable)]
    [TestCase(ClientMetadataFailure.Rejected)]
    public async Task Find_ANewMetadataClientWhoseDocumentFails_IsUnknown_AndStoresNothing(ClientMetadataFailure failure)
    {
        _fetcher.Setup(f => f.FetchAsync(Url, It.IsAny<CancellationToken>())).ReturnsAsync(new ClientMetadataFetch(null, failure));

        var lookup = await Registry().FindAsync(Url, Network, default);

        Assert.That(lookup.Status, Is.EqualTo(ClientLookupStatus.Unknown), "there is no older copy to fall back on for a client that was never fetched");
        Assert.That(await ClientIdsAsync(), Is.Empty);
    }

    // The older copy of a document that cannot be downloaded again: used through an outage, never against an answer of "no".

    [Test]
    public async Task Find_ADocumentDueForRefresh_WhenTheHostIsUnavailable_KeepsServingTheOlderCopyForAWeek()
    {
        await _db.SeedAsync(Client(Url, Now.AddDays(-3), source: OAuthClientSource.Cimd, fetchedAt: Now.AddDays(-2)));
        _fetcher.Setup(f => f.FetchAsync(Url, It.IsAny<CancellationToken>())).ReturnsAsync(ClientMetadataFetch.Unavailable());

        var lookup = await Registry().FindAsync(Url, Network, default);

        Assert.That(lookup.Status, Is.EqualTo(ClientLookupStatus.Found));
        Assert.That(lookup.Client!.Name, Is.EqualTo(Url), "the stored copy, untouched");
    }

    [Test]
    public async Task Find_ADocumentDueForRefresh_WhenTheHostIsUnavailableForMoreThanAWeek_IsUnknown()
    {
        await _db.SeedAsync(Client(Url, Now.AddDays(-30), source: OAuthClientSource.Cimd, fetchedAt: Now.AddDays(-8)));
        _fetcher.Setup(f => f.FetchAsync(Url, It.IsAny<CancellationToken>())).ReturnsAsync(ClientMetadataFetch.Unavailable());

        Assert.That((await Registry().FindAsync(Url, Network, default)).Status, Is.EqualTo(ClientLookupStatus.Unknown));
    }

    [Test]
    public async Task Find_ADocumentDueForRefresh_WhenTheHostSaysNo_IsUnknownAtOnce_EvenWithAFreshCopy()
    {
        // 404, 410, a document that is wrong or names another client, an address that is not allowed any more: a decision of the host, not an outage.
        await _db.SeedAsync(Client(Url, Now.AddDays(-3), source: OAuthClientSource.Cimd, fetchedAt: Now.AddDays(-2)));
        _fetcher.Setup(f => f.FetchAsync(Url, It.IsAny<CancellationToken>())).ReturnsAsync(ClientMetadataFetch.Rejected());

        var lookup = await Registry().FindAsync(Url, Network, default);

        Assert.That(lookup.Status, Is.EqualTo(ClientLookupStatus.Unknown));
        Assert.That(lookup.Client, Is.Null);
    }

    // A refresh is limited per client, not by the budget of the caller's network: a caller that used up its own budget would otherwise keep a copy the vendor
    // has changed since (old redirect addresses) in force for the whole week of the tolerance.

    [Test]
    public async Task Find_ADocumentDueForRefresh_OfANetworkOverItsBudget_IsStillDownloaded_AndTheAnswerOfTheHostCounts()
    {
        var registry = Registry(newClientsPerHour: 1);
        Assert.That((await registry.RegisterAsync("x", null, [Redirect], Network, default)).Status, Is.EqualTo(ClientLookupStatus.Found), "the network spends its budget");
        await _db.SeedAsync(Client(Url, Now.AddDays(-3), source: OAuthClientSource.Cimd, fetchedAt: Now.AddDays(-2)));
        _fetcher.Setup(f => f.FetchAsync(Url, It.IsAny<CancellationToken>())).ReturnsAsync(ClientMetadataFetch.Rejected());

        var lookup = await registry.FindAsync(Url, Network, default);

        Assert.That(lookup.Status, Is.EqualTo(ClientLookupStatus.Unknown), "the older copy does not outlive the answer of the vendor");
        Assert.That(lookup.Client, Is.Null);
        _fetcher.Verify(f => f.FetchAsync(Url, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task Find_ARefresh_CostsTheNetworkNothing()
    {
        var registry = Registry(newClientsPerHour: 1);
        await _db.SeedAsync(Client(Url, Now.AddDays(-3), source: OAuthClientSource.Cimd, fetchedAt: Now.AddDays(-2)));
        _fetcher.Setup(f => f.FetchAsync(Url, It.IsAny<CancellationToken>())).ReturnsAsync(ClientMetadataFetch.Unavailable());

        Assert.That((await registry.FindAsync(Url, Network, default)).Status, Is.EqualTo(ClientLookupStatus.Found));

        Assert.That((await registry.RegisterAsync("x", null, [Redirect], Network, default)).Status, Is.EqualTo(ClientLookupStatus.Found), "the one unit of the budget is still there");
    }

    [Test]
    public async Task Find_ADocumentDueForRefresh_WhenTheHostIsUnavailable_IsNotDownloadedAgainUntilTheBackoffEnds()
    {
        // A refresh that fails writes nothing to the client, so without the backoff every anonymous authorization would download the document again.
        await _db.SeedAsync(Client(Url, Now.AddDays(-3), source: OAuthClientSource.Cimd, fetchedAt: Now.AddDays(-2)));
        _fetcher.Setup(f => f.FetchAsync(Url, It.IsAny<CancellationToken>())).ReturnsAsync(ClientMetadataFetch.Unavailable());

        var statuses = new List<ClientLookupStatus>();
        for (var i = 0; i < 5; i++)
        {
            statuses.Add((await Registry().FindAsync(Url, Network, default)).Status);
        }

        Assert.That(statuses, Is.All.EqualTo(ClientLookupStatus.Found), "the older copy serves through the outage");
        _fetcher.Verify(f => f.FetchAsync(Url, It.IsAny<CancellationToken>()), Times.Once, "one download, then the backoff");

        _time.Advance(ClientMetadataRefreshes.Backoff - TimeSpan.FromSeconds(1));
        await Registry().FindAsync(Url, Network, default);
        _fetcher.Verify(f => f.FetchAsync(Url, It.IsAny<CancellationToken>()), Times.Once, "still within the backoff");

        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.That((await Registry().FindAsync(Url, Network, default)).Status, Is.EqualTo(ClientLookupStatus.Found));
        _fetcher.Verify(f => f.FetchAsync(Url, It.IsAny<CancellationToken>()), Times.Exactly(2), "the backoff is over, the host is asked again");
    }

    [Test]
    public async Task Find_DuringTheBackoffAfterAnAnswerOfNo_IsUnknown_WithoutADownload()
    {
        await _db.SeedAsync(Client(Url, Now.AddDays(-3), source: OAuthClientSource.Cimd, fetchedAt: Now.AddDays(-2)));
        _fetcher.Setup(f => f.FetchAsync(Url, It.IsAny<CancellationToken>())).ReturnsAsync(ClientMetadataFetch.Rejected());

        var statuses = new List<ClientLookupStatus>();
        for (var i = 0; i < 3; i++)
        {
            statuses.Add((await Registry().FindAsync(Url, Network, default)).Status);
        }

        Assert.That(statuses, Is.All.EqualTo(ClientLookupStatus.Unknown), "the last attempt was no outage, so the older copy never serves");
        _fetcher.Verify(f => f.FetchAsync(Url, It.IsAny<CancellationToken>()), Times.Once, "a host that says no is not asked on every authorization either");
    }

    [Test]
    public async Task Find_ADocumentPastTheToleranceDuringTheBackoff_IsUnknown_WithoutADownload()
    {
        await _db.SeedAsync(Client(Url, Now.AddDays(-30), source: OAuthClientSource.Cimd, fetchedAt: Now.AddDays(-8)));
        _fetcher.Setup(f => f.FetchAsync(Url, It.IsAny<CancellationToken>())).ReturnsAsync(ClientMetadataFetch.Unavailable());
        Assert.That((await Registry().FindAsync(Url, Network, default)).Status, Is.EqualTo(ClientLookupStatus.Unknown));

        var lookup = await Registry().FindAsync(Url, Network, default);

        Assert.That(lookup.Status, Is.EqualTo(ClientLookupStatus.Unknown));
        _fetcher.Verify(f => f.FetchAsync(Url, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task Find_AuthorizationsThatComeDuringADownload_ShareIt()
    {
        await _db.SeedAsync(Client(Url, Now.AddDays(-3), source: OAuthClientSource.Cimd, fetchedAt: Now.AddDays(-2)));
        var download = new TaskCompletionSource<ClientMetadataFetch>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _fetcher.Setup(f => f.FetchAsync(Url, It.IsAny<CancellationToken>())).Returns(() =>
        {
            started.TrySetResult();
            return download.Task;
        });

        var first = Registry().FindAsync(Url, Network, default);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var second = Registry().FindAsync(Url, Network, default);
        await Task.Delay(100);
        download.SetResult(ClientMetadataFetch.Unavailable());
        var lookups = await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.That(lookups.Select(l => l.Status), Is.All.EqualTo(ClientLookupStatus.Found), "both get the outcome of the one download");
        _fetcher.Verify(f => f.FetchAsync(Url, It.IsAny<CancellationToken>()), Times.Once, "the second waits for the download in flight instead of starting one");
    }

    [Test]
    public async Task Find_ADocumentStillWithinItsDay_IsNotFetchedAgain()
    {
        await _db.SeedAsync(Client(Url, Now.AddDays(-3), source: OAuthClientSource.Cimd, fetchedAt: Now.AddHours(-23)));

        var lookup = await Registry().FindAsync(Url, Network, default);

        Assert.That(lookup.Status, Is.EqualTo(ClientLookupStatus.Found));
        _fetcher.Verify(f => f.FetchAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never, "23 hours is inside the 24 of the cache");
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("has space")]
    [TestCase("tab\there")]
    [TestCase("nonascii-é")]
    public async Task Find_AMalformedClientId_IsUnknown(string? clientId)
    {
        var lookup = await Registry().FindAsync(clientId, Network, default);

        Assert.That(lookup.Status, Is.EqualTo(ClientLookupStatus.Unknown));
    }

    // D-118: an address with a letter of another alphabet in its host (the lookalike of a vendor's) is no client, costs no budget and downloads nothing.
    [TestCase("https://cl\u0430ude.ai/oauth/client.json", TestName = "CyrillicA")]
    [TestCase("https://m\u00FCnchen.de/client.json", TestName = "Umlaut")]
    public async Task Find_AMetadataClientIdWithANonAsciiHost_IsUnknown_AndCostsNothing(string clientId)
    {
        var registry = Registry(maxClients: 100, newClientsPerHour: 1);

        Assert.That((await registry.FindAsync(clientId, Network, default)).Status, Is.EqualTo(ClientLookupStatus.Unknown));

        _fetcher.Verify(f => f.FetchAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _fetcher.Setup(f => f.FetchAsync(Url, It.IsAny<CancellationToken>())).ReturnsAsync(ClientMetadataFetch.Fetched(new ClientMetadata(Url, "Example", null, [Redirect])));
        Assert.That((await registry.FindAsync(Url, Network, default)).Status, Is.EqualTo(ClientLookupStatus.Found), "the one unit of the budget is still there");
    }

    [Test]
    public async Task Find_AClientIdLongerThanTheColumn_IsUnknown()
    {
        var lookup = await Registry().FindAsync("https://example.com/" + new string('a', OAuthClient.ClientIdMaxLength), Network, default);

        Assert.That(lookup.Status, Is.EqualTo(ClientLookupStatus.Unknown));
        _fetcher.Verify(f => f.FetchAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
