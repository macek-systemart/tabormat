using Fluxor;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Store.Auth;

namespace Tabormat.Frontend.Store.Inbox;

public class InboxEffects
{
    /// <summary>How long an answer stays fresh for the plain request that every opened page makes (no polling, D-101).</summary>
    public static readonly TimeSpan MinRefreshInterval = TimeSpan.FromSeconds(30);

    private readonly ITabormatApiClient _apiClient;
    private readonly IState<AuthState> _authState;
    private readonly IState<InboxState> _inboxState;
    private readonly TimeProvider _time;

    // Of the requests in flight only the last one may write its answer (an older one can come back later than a newer one).
    private int _sequence;

    public InboxEffects(ITabormatApiClient apiClient, IState<AuthState> authState, IState<InboxState> inboxState, TimeProvider time)
    {
        _apiClient = apiClient;
        _authState = authState;
        _inboxState = inboxState;
        _time = time;
    }

    [EffectMethod]
    public async Task HandleInboxUnreadCountRequestedAction(InboxUnreadCountRequestedAction action, IDispatcher dispatcher)
    {
        // Only a signed-in organizer has a mailbox: the admin is refused by every endpoint of it (D-098) and a parent has none,
        // so for them nothing is requested (and nothing is shown).
        var auth = _authState.Value;
        if (auth.TeamRole is not null || !string.Equals(auth.Role, "Organizer", StringComparison.OrdinalIgnoreCase)
            || auth.OrganizerId is not { } organizerId || organizerId == Guid.Empty)
        {
            return;
        }

        var now = _time.GetUtcNow();
        var current = _inboxState.Value;
        if (!action.Force && (current.IsLoading || (current.LoadedAt is { } loadedAt && now - loadedAt < MinRefreshInterval)))
        {
            return;
        }

        var sequence = Interlocked.Increment(ref _sequence);
        dispatcher.Dispatch(new InboxUnreadCountLoadingAction());
        try
        {
            var response = await _apiClient.GetInboxUnreadCountAsync(organizerId);
            if (IsCurrent(sequence, organizerId))
            {
                dispatcher.Dispatch(new InboxUnreadCountLoadedAction(response.UnreadCount, _time.GetUtcNow()));
            }
        }
        catch (Exception)
        {
            // The badge is a convenience: without an answer it keeps what it showed.
            if (IsCurrent(sequence, organizerId))
            {
                dispatcher.Dispatch(new InboxUnreadCountFailedAction());
            }
        }
    }

    // The answer belongs to the organizer who is still signed in and is the one asked for last.
    private bool IsCurrent(int sequence, Guid organizerId) =>
        sequence == Volatile.Read(ref _sequence) && _authState.Value.TeamRole is null && _authState.Value.OrganizerId == organizerId;
}
