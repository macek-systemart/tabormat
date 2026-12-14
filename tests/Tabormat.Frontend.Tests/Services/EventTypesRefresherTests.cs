using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Services;

// D-092: the menu and the summaries are named after the types of the events of the user, so the types are read again
// after the organizer creates, changes or deletes an event.
[TestFixture]
public class EventTypesRefresherTests
{
    private MeApi _api = null!;
    private RecordingDispatcher _dispatcher = null!;
    private EventTypesRefresher _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _api = new MeApi();
        _dispatcher = new RecordingDispatcher();
        _sut = new EventTypesRefresher(_api);
    }

    [Test]
    public async Task Refresh_ReadsTheCurrentUser_AndDispatchesItsTypes()
    {
        _api.Result = new CurrentUserResponse { EventTypes = [EventType.Camp, EventType.Training] };

        await _sut.RefreshAsync(_dispatcher);

        var refreshed = _dispatcher.OfType<EventTypesRefreshedAction>().Single();
        Assert.That(refreshed.EventTypes, Is.EqualTo(new[] { EventType.Camp, EventType.Training }));
    }

    // The last event of a type deleted: a known empty context is dispatched too (the menu goes back to "Tábory").
    [Test]
    public async Task Refresh_EmptyContext_IsDispatchedAsEmpty()
    {
        _api.Result = new CurrentUserResponse { EventTypes = [] };

        await _sut.RefreshAsync(_dispatcher);

        Assert.That(_dispatcher.OfType<EventTypesRefreshedAction>().Single().EventTypes, Is.Empty);
    }

    // A server that sends no types (a parent, an older server) leaves the names as they were.
    [Test]
    public async Task Refresh_AnswerWithoutTypes_DispatchesNothing()
    {
        _api.Result = new CurrentUserResponse { EventTypes = null };

        await _sut.RefreshAsync(_dispatcher);

        Assert.That(_dispatcher.Actions, Is.Empty);
    }

    // A failed read must not fail the save or the delete that asked for it: the names only lag behind until a reload.
    [TestCase(typeof(HttpRequestException))]
    [TestCase(typeof(InvalidOperationException))]
    public async Task Refresh_ApiFails_DispatchesNothing_AndDoesNotThrow(Type failure)
    {
        _api.Failure = (Exception)Activator.CreateInstance(failure, "failed")!;

        await _sut.RefreshAsync(_dispatcher);

        Assert.That(_dispatcher.Actions, Is.Empty);
    }

    private sealed class MeApi : FakeTabormatApiClientBase
    {
        public CurrentUserResponse Result { get; set; } = new();
        public Exception? Failure { get; set; }

        public override Task<CurrentUserResponse> GetCurrentUserAsync(CancellationToken cancellationToken = default) =>
            Failure is null ? Task.FromResult(Result) : Task.FromException<CurrentUserResponse>(Failure);
    }
}
