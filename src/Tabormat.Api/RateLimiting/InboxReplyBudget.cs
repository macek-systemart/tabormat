namespace Tabormat.Api.RateLimiting;

/// <summary>
/// The replies a user may send from the mailbox in an hour (<c>RateLimiting:InboxReplyPermitLimit</c>, 30 by default): the answer goes through the outbox and the organization's SMTP
/// server, so the limit guards the reputation of its sender and the quota of its mail provider; the budget is the user's, not a connection's. Only the REST action of the application
/// asks it: a reply an AI assistant writes is a draft that a person sends through that action (D-120, third correction round), so no tool counts replies. A fixed window per user that
/// starts with the first reply (like the other limits of the API: a burst on either side of the boundary can be twice the limit, B-385).
/// </summary>
public sealed class InboxReplyBudget(int permitLimit, TimeProvider timeProvider)
{
    private static readonly TimeSpan Window = TimeSpan.FromHours(1);

    private readonly object _gate = new();
    private readonly Dictionary<Guid, (DateTimeOffset Start, int Count)> _users = [];

    public int PermitLimit => permitLimit;

    /// <summary>Spends a reply of the user; false (and the time until the window ends) when the user sent the number allowed this hour.</summary>
    public bool TryAcquire(Guid userId, out TimeSpan retryAfter)
    {
        var now = timeProvider.GetUtcNow();
        lock (_gate)
        {
            if (_users.Count > 4096)
            {
                foreach (var expired in _users.Where(entry => now - entry.Value.Start >= Window).Select(entry => entry.Key).ToList())
                {
                    _users.Remove(expired);
                }
            }

            if (!_users.TryGetValue(userId, out var state) || now - state.Start >= Window)
            {
                state = (now, 0);
            }

            if (state.Count >= permitLimit)
            {
                retryAfter = state.Start + Window - now;
                return false;
            }

            _users[userId] = (state.Start, state.Count + 1);
            retryAfter = TimeSpan.Zero;
            return true;
        }
    }
}
