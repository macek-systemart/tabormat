using Microsoft.Extensions.Time.Testing;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Store.Inbox;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Store.Inbox;

[TestFixture]
public class InboxEffectsTests
{
    private static readonly Guid OrganizerId = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private UnreadCountApiClient _apiClient = null!;
    private FakeState<AuthState> _auth = null!;
    private FakeState<InboxState> _inbox = null!;
    private FakeTimeProvider _time = null!;
    private RecordingDispatcher _dispatcher = null!;
    private InboxEffects _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _apiClient = new UnreadCountApiClient();
        _auth = new FakeState<AuthState>(new AuthState { IsAuthenticated = true, Role = "Organizer", OrganizerId = OrganizerId, IsStoreInitialized = true });
        _inbox = new FakeState<InboxState>();
        _time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero));
        _dispatcher = new RecordingDispatcher();
        // The real store feeds the dispatched actions through the reducers: the effects read the state back.
        _dispatcher.OnDispatch = action => _inbox.SetStateWithoutNotify(action switch
        {
            InboxUnreadCountLoadingAction => InboxReducers.ReduceInboxUnreadCountLoadingAction(_inbox.Value),
            InboxUnreadCountLoadedAction loaded => InboxReducers.ReduceInboxUnreadCountLoadedAction(_inbox.Value, loaded),
            InboxUnreadCountFailedAction => InboxReducers.ReduceInboxUnreadCountFailedAction(_inbox.Value),
            _ => _inbox.Value,
        });
        _sut = new InboxEffects(_apiClient, _auth, _inbox, _time);
    }

    [Test]
    public async Task Requested_AsksTheServerOfTheOrganizer_AndStoresTheNumberWithTheTimeOfTheAnswer()
    {
        _apiClient.Unread = 7;

        await _sut.HandleInboxUnreadCountRequestedAction(new InboxUnreadCountRequestedAction(), _dispatcher);

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.AskedFor, Is.EqualTo(new[] { OrganizerId }));
            Assert.That(_dispatcher.Actions, Is.EqualTo(new object[]
            {
                new InboxUnreadCountLoadingAction(), new InboxUnreadCountLoadedAction(7, _time.GetUtcNow()),
            }));
            Assert.That(_inbox.Value.UnreadCount, Is.EqualTo(7));
            Assert.That(_inbox.Value.IsLoaded, Is.True);
        });
    }

    // D-101: no polling. Every page the organizer opens asks, but the answer is trusted for a while.
    [Test]
    public async Task Requested_WhileTheLastAnswerIsFresh_AsksNothing()
    {
        await _sut.HandleInboxUnreadCountRequestedAction(new InboxUnreadCountRequestedAction(), _dispatcher);
        _time.Advance(InboxEffects.MinRefreshInterval - TimeSpan.FromSeconds(1));
        _dispatcher.Clear();

        await _sut.HandleInboxUnreadCountRequestedAction(new InboxUnreadCountRequestedAction(), _dispatcher);

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.AskedFor, Has.Count.EqualTo(1));
            Assert.That(_dispatcher.Actions, Is.Empty);
        });
    }

    [Test]
    public async Task Requested_AfterTheAnswerWentStale_AsksAgain()
    {
        _apiClient.Unread = 2;
        await _sut.HandleInboxUnreadCountRequestedAction(new InboxUnreadCountRequestedAction(), _dispatcher);
        _time.Advance(InboxEffects.MinRefreshInterval);
        _apiClient.Unread = 5;

        await _sut.HandleInboxUnreadCountRequestedAction(new InboxUnreadCountRequestedAction(), _dispatcher);

        Assert.That(_apiClient.AskedFor, Has.Count.EqualTo(2));
        Assert.That(_inbox.Value.UnreadCount, Is.EqualTo(5));
    }

    // A change the organizer has just made (read, archived, deleted) must show at once, fresh answer or not.
    [Test]
    public async Task Requested_Forced_AsksAtOnce_EvenWhenTheAnswerIsFresh()
    {
        _apiClient.Unread = 4;
        await _sut.HandleInboxUnreadCountRequestedAction(new InboxUnreadCountRequestedAction(), _dispatcher);
        _apiClient.Unread = 3;

        await _sut.HandleInboxUnreadCountRequestedAction(new InboxUnreadCountRequestedAction(Force: true), _dispatcher);

        Assert.That(_apiClient.AskedFor, Has.Count.EqualTo(2));
        Assert.That(_inbox.Value.UnreadCount, Is.EqualTo(3));
    }

    [Test]
    public async Task Requested_WhileAnAnswerIsOnTheWay_DoesNotAskTwice()
    {
        _inbox.SetStateWithoutNotify(new InboxState { IsLoading = true });

        await _sut.HandleInboxUnreadCountRequestedAction(new InboxUnreadCountRequestedAction(), _dispatcher);

        Assert.That(_apiClient.AskedFor, Is.Empty);
    }

    // The admin is refused by every endpoint of the mailbox (D-098) and a parent has none: they never ask.
    [TestCase("Admin", true)]
    [TestCase("Parent", true)]
    [TestCase(null, false)]
    [TestCase("Organizer", false)]
    [TestCase("Organizer", true, TeamRole.Leader)]
    [TestCase("Organizer", true, TeamRole.Viewer)]
    public async Task Requested_ForAnyoneButASignedInOwner_AsksNothing(string? role, bool hasOrganizerId, TeamRole? teamRole = null)
    {
        _auth.SetStateWithoutNotify(new AuthState
        {
            IsAuthenticated = role is not null, Role = role, TeamRole = teamRole, UserId = Guid.NewGuid(), OrganizerId = hasOrganizerId ? OrganizerId : null,
        });

        await _sut.HandleInboxUnreadCountRequestedAction(new InboxUnreadCountRequestedAction(Force: true), _dispatcher);

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.AskedFor, Is.Empty);
            Assert.That(_dispatcher.Actions, Is.Empty);
        });
    }

    // The badge is a convenience: a failure keeps what it showed, with no toast and no exception.
    [Test]
    public async Task Requested_ApiFails_KeepsTheNumberItShowed_AndSaysSoWithoutAToast()
    {
        _apiClient.Unread = 6;
        await _sut.HandleInboxUnreadCountRequestedAction(new InboxUnreadCountRequestedAction(), _dispatcher);
        _apiClient.Failure = new HttpRequestException("Connection refused");
        _dispatcher.Clear();

        await _sut.HandleInboxUnreadCountRequestedAction(new InboxUnreadCountRequestedAction(Force: true), _dispatcher);

        Assert.Multiple(() =>
        {
            Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new InboxUnreadCountLoadingAction(), new InboxUnreadCountFailedAction() }));
            Assert.That(_inbox.Value.UnreadCount, Is.EqualTo(6));
            Assert.That(_inbox.Value.IsLoading, Is.False, "a failed request does not block the next one");
        });
    }

    // Two requests in flight (a forced one right after a plain one): the older answer may arrive later and must not overwrite the newer.
    [Test]
    public async Task Requested_AnOlderAnswerArrivingLate_DoesNotOverwriteTheNewerOne()
    {
        var older = new TaskCompletionSource<InboxUnreadCountResponse>();
        var newer = new TaskCompletionSource<InboxUnreadCountResponse>();
        _apiClient.Pending.Enqueue(older);
        _apiClient.Pending.Enqueue(newer);

        var first = _sut.HandleInboxUnreadCountRequestedAction(new InboxUnreadCountRequestedAction(Force: true), _dispatcher);
        var second = _sut.HandleInboxUnreadCountRequestedAction(new InboxUnreadCountRequestedAction(Force: true), _dispatcher);
        newer.SetResult(new InboxUnreadCountResponse { UnreadCount = 1 });
        await second;
        older.SetResult(new InboxUnreadCountResponse { UnreadCount = 9 });
        await first;

        Assert.That(_inbox.Value.UnreadCount, Is.EqualTo(1));
    }

    // Logout (or another organizer signing in) while the request is on the way: the number of the old mailbox is not shown to the next one.
    [Test]
    public async Task Requested_TheOrganizerSignsOutBeforeTheAnswerComes_TheAnswerIsDropped()
    {
        var pending = new TaskCompletionSource<InboxUnreadCountResponse>();
        _apiClient.Pending.Enqueue(pending);
        var request = _sut.HandleInboxUnreadCountRequestedAction(new InboxUnreadCountRequestedAction(), _dispatcher);

        _auth.SetStateWithoutNotify(new AuthState());
        pending.SetResult(new InboxUnreadCountResponse { UnreadCount = 12 });
        await request;

        Assert.That(_dispatcher.Actions.OfType<InboxUnreadCountLoadedAction>(), Is.Empty);
    }

    private sealed class UnreadCountApiClient : FakeTabormatApiClientBase
    {
        public int Unread { get; set; }
        public Exception? Failure { get; set; }
        public List<Guid> AskedFor { get; } = [];
        public Queue<TaskCompletionSource<InboxUnreadCountResponse>> Pending { get; } = new();

        public override Task<InboxUnreadCountResponse> GetInboxUnreadCountAsync(Guid organizerId, Guid? campId = null, CancellationToken cancellationToken = default)
        {
            AskedFor.Add(organizerId);
            if (Pending.Count > 0)
            {
                return Pending.Dequeue().Task;
            }

            return Failure is null
                ? Task.FromResult(new InboxUnreadCountResponse { UnreadCount = Unread })
                : Task.FromException<InboxUnreadCountResponse>(Failure);
        }
    }
}
