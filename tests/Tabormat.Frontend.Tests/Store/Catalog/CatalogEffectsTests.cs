using System.Net;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Store.Catalog;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Store.Catalog;

[TestFixture]
public class CatalogEffectsTests
{
    private CatalogApiClient _apiClient = null!;
    private RecordingDispatcher _dispatcher = null!;
    private CatalogEffects _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _apiClient = new CatalogApiClient();
        _dispatcher = new RecordingDispatcher();
        _sut = new CatalogEffects(_apiClient);
    }

    // The label belongs to the public and sign-in pages too: the catalog is loaded once at app start,
    // before anyone signs in.
    [Test]
    public async Task StoreInitialized_LoadsTheCatalogOnce_AndDispatchesIt()
    {
        _apiClient.Result = new CatalogInfoResponse([EventType.Camp]);

        await _sut.HandleStoreInitializedAction(_dispatcher);

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.Calls, Is.EqualTo(1));
            Assert.That(_dispatcher.OfType<CatalogLoadedAction>().Single().CatalogEventTypes, Is.EqualTo(new[] { EventType.Camp }));
        });
    }

    // D-092: the public catalog and the parent's menu are named after the types of the events the catalog offers.
    [Test]
    public async Task StoreInitialized_PassesTheTypesTheCatalogOffers()
    {
        var offered = new List<EventType> { EventType.Training };
        _apiClient.Result = new CatalogInfoResponse(offered);

        await _sut.HandleStoreInitializedAction(_dispatcher);

        var loaded = _dispatcher.OfType<CatalogLoadedAction>().Single();
        Assert.That(loaded.CatalogEventTypes, Is.EqualTo(new[] { EventType.Training }));
    }

    // The single event mode: the home page shows what the answer carries instead of the catalog.
    [Test]
    public async Task StoreInitialized_PassesTheSingleEventOfTheInstance()
    {
        var home = new SingleEventHomeResponse { Text = "Teď nic nevypisujeme.", OrganizationName = "Orlíci z.s." };
        _apiClient.Result = new CatalogInfoResponse([EventType.Camp], home);

        await _sut.HandleStoreInitializedAction(_dispatcher);

        Assert.That(_dispatcher.OfType<CatalogLoadedAction>().Single().SingleEvent, Is.SameAs(home));
    }

    [Test]
    public async Task StoreInitialized_WithoutTheMode_PassesNoSingleEvent()
    {
        _apiClient.Result = new CatalogInfoResponse([EventType.Camp]);

        await _sut.HandleStoreInitializedAction(_dispatcher);

        Assert.That(_dispatcher.OfType<CatalogLoadedAction>().Single().SingleEvent, Is.Null);
    }

    // The single event mode is live (the registration opens, the event fills up): a page that shows it asks again and the new answer replaces the old one.
    [Test]
    public async Task Refresh_LoadsTheCatalogAgain_AndDispatchesTheNewAnswer()
    {
        var home = new SingleEventHomeResponse { Text = "Teď nic nevypisujeme.", OrganizationName = "Orlíci z.s." };
        _apiClient.Result = new CatalogInfoResponse([EventType.Camp], home);

        await _sut.HandleStoreInitializedAction(_dispatcher);
        _apiClient.Result = new CatalogInfoResponse([EventType.Camp]);
        await _sut.HandleRefreshCatalogAction(_dispatcher);

        var loaded = _dispatcher.OfType<CatalogLoadedAction>().ToList();
        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.Calls, Is.EqualTo(2));
            Assert.That(loaded.Select(l => l.SingleEvent), Is.EqualTo(new[] { home, null }), "the second answer says the instance left the mode");
        });
    }

    [Test]
    public async Task Refresh_ApiFails_SaysSoWithoutAToast_AndDoesNotThrow()
    {
        _apiClient.Failure = new HttpRequestException("Connection refused");

        await _sut.HandleRefreshCatalogAction(_dispatcher);

        Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new CatalogFailedAction() }));
    }

    // The label is cosmetic: an unreachable API or a 5xx leaves the app without it, silently; the catalog is then named "akce".
    [TestCase(typeof(HttpRequestException))]
    [TestCase(typeof(ApiException))]
    public async Task StoreInitialized_ApiFails_SaysSoWithoutAToast_AndDoesNotThrow(Type failure)
    {
        _apiClient.Failure = failure == typeof(ApiException)
            ? new ApiException("error", (int)HttpStatusCode.InternalServerError, "", new Dictionary<string, IEnumerable<string>>(), null!)
            : new HttpRequestException("Connection refused");

        await _sut.HandleStoreInitializedAction(_dispatcher);

        Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new CatalogFailedAction() }));
    }

    private sealed class CatalogApiClient : FakeTabormatApiClientBase
    {
        public CatalogInfoResponse Result { get; set; } = new([]);
        public Exception? Failure { get; set; }
        public int Calls { get; private set; }

        public override Task<CatalogInfoResponse> GetCatalogAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            return Failure is null ? Task.FromResult(Result) : Task.FromException<CatalogInfoResponse>(Failure);
        }
    }
}
