using Tabormat.Application.Services;

namespace Tabormat.Application.Security;

/// <summary>The e-mails anyone who knows an address can have sent to it.</summary>
public enum AccountMail
{
    /// <summary>"Účet s tímto e-mailem už máte" to a registration of an address that has an account.</summary>
    ExistingAccountNotice,

    /// <summary>The link of a password reset (a request is counted whether the account exists or not).</summary>
    PasswordReset,

    TeamInvitation,

    /// <summary>Verification of a contact address, across all requesting accounts.</summary>
    ContactVerification,
}

/// <summary>
/// At most <see cref="PerHour"/> e-mails of a kind to one address in a sliding hour, so that the forms anyone can fill in (registration, forgotten password) do not
/// fill somebody's mailbox; the limit of the IP address does not stop a requester with many. The request over the limit gets the same answer as any other, so the
/// limit tells nothing about the account. Held in the memory of the process (the API runs as one instance); a restart forgets it.
/// </summary>
public sealed class AccountMailLimiter(TimeProvider timeProvider)
{
    public const int PerHour = 3;

    private static readonly TimeSpan Window = TimeSpan.FromHours(1);

    private readonly Dictionary<(AccountMail Kind, string Email), List<DateTimeOffset>> _sent = [];
    private readonly object _gate = new();
    private DateTimeOffset _nextSweep = DateTimeOffset.MinValue;

    /// <summary>Takes a slot for one e-mail of the kind to the address; false when the address had <see cref="PerHour"/> in the last hour.</summary>
    public bool TryAcquire(AccountMail kind, string email)
    {
        var now = timeProvider.GetUtcNow();
        var key = (kind, AccountEmail.Normalize(email));
        lock (_gate)
        {
            Sweep(now);
            if (!_sent.TryGetValue(key, out var times))
            {
                times = new List<DateTimeOffset>(PerHour);
                _sent[key] = times;
            }

            Expire(times, now);
            if (times.Count >= PerHour)
            {
                return false;
            }

            times.Add(now);
            return true;
        }
    }

    /// <summary>Gives back a slot taken by <see cref="TryAcquire"/> for an e-mail that in the end did not go (its request failed).</summary>
    public void Release(AccountMail kind, string email)
    {
        var key = (kind, AccountEmail.Normalize(email));
        lock (_gate)
        {
            if (_sent.TryGetValue(key, out var times) && times.Count > 0)
            {
                // The slots are taken in time order and the one given back is the newest.
                times.RemoveAt(times.Count - 1);
                if (times.Count == 0)
                {
                    _sent.Remove(key);
                }
            }
        }
    }

    private static void Expire(List<DateTimeOffset> times, DateTimeOffset now) => times.RemoveAll(sent => now - sent >= Window);

    // The addresses nobody asked for in the last hour are dropped, so that a flood of distinct addresses does not keep the memory.
    private void Sweep(DateTimeOffset now)
    {
        if (now < _nextSweep)
        {
            return;
        }

        _nextSweep = now + Window;
        foreach (var (key, times) in _sent.ToList())
        {
            Expire(times, now);
            if (times.Count == 0)
            {
                _sent.Remove(key);
            }
        }
    }
}
