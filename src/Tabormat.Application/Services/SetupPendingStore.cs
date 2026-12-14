using System.Security.Cryptography;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

/// <summary>
/// What the first-run wizard collected and the server holds between sending the owner the code and the owner entering it. Kept in memory only
/// (one API instance serves one organization, and an API that restarts in the middle just asks the owner for a new code), keyed by the owner's
/// e-mail. It holds the password only as a BCrypt hash and the SMTP password only as the cipher text of the key of the instance, never the plain text.
/// </summary>
public sealed class SetupPendingStore
{
    /// <summary>The most open setups at once: the wizard has one owner, so anything beyond a few is somebody probing.</summary>
    public const int MaxEntries = 10;

    /// <summary>Codes (or failed tries to send one) per e-mail per <see cref="SendWindow"/>.</summary>
    public const int MaxSendsPerWindow = 5;

    public static readonly TimeSpan SendWindow = TimeSpan.FromHours(1);

    /// <summary>How long a code is valid.</summary>
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(15);

    /// <summary>Wrong codes after which the code is used up and a new one has to be sent.</summary>
    public const int MaxAttempts = 5;

    private readonly object _gate = new();
    private readonly Dictionary<string, SetupPending> _pending = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<DateTime>> _sends = new(StringComparer.Ordinal);

    /// <summary>
    /// Counts a try to send the code to <paramref name="email"/>; false when the e-mail has had <see cref="MaxSendsPerWindow"/> of them in
    /// <see cref="SendWindow"/> or when too many other setups are open.
    /// </summary>
    public bool TryRegisterSend(string email, DateTime now)
    {
        lock (_gate)
        {
            Purge(now);
            if (!_sends.TryGetValue(email, out var sends))
            {
                if (_sends.Count >= MaxEntries)
                {
                    return false;
                }

                sends = _sends[email] = [];
            }

            if (sends.Count >= MaxSendsPerWindow)
            {
                return false;
            }

            sends.Add(now);
            return true;
        }
    }

    /// <summary>Stores the setup the code was sent for; a new one for the same e-mail replaces the old one (and its code).</summary>
    public void Put(string email, SetupPending pending)
    {
        lock (_gate)
        {
            _pending[email] = pending;
        }
    }

    /// <summary>
    /// Checks <paramref name="codeHash"/> against the code of the pending setup. The try is counted before the comparison, so concurrent guesses
    /// cannot exceed <see cref="MaxAttempts"/>; the right code takes the setup out of the store (it can be used once).
    /// </summary>
    public (SetupCodeCheck Result, SetupPending? Pending) TakeIfCodeMatches(string email, byte[]? codeHash, DateTime now)
    {
        lock (_gate)
        {
            Purge(now);
            if (!_pending.TryGetValue(email, out var pending))
            {
                return (SetupCodeCheck.NoCode, null);
            }

            if (pending.AttemptsLeft <= 0)
            {
                _pending.Remove(email);
                return (SetupCodeCheck.TooManyAttempts, null);
            }

            pending.AttemptsLeft--;
            if (codeHash is not null && CryptographicOperations.FixedTimeEquals(pending.CodeHash, codeHash))
            {
                // The address is set up: its sends no longer count against the limit (an instance the tests keep open sets up many owners).
                _pending.Remove(email);
                _sends.Remove(email);
                return (SetupCodeCheck.Matches, pending);
            }

            if (pending.AttemptsLeft <= 0)
            {
                _pending.Remove(email);
                return (SetupCodeCheck.TooManyAttempts, null);
            }

            return (SetupCodeCheck.Wrong, null);
        }
    }

    /// <summary>Forgets every setup that is open and the counts of the codes sent (the instance is set up).</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _pending.Clear();
            _sends.Clear();
        }
    }

    private void Purge(DateTime now)
    {
        foreach (var email in _pending.Where(p => p.Value.ExpiresAt <= now).Select(p => p.Key).ToList())
        {
            _pending.Remove(email);
        }

        foreach (var (email, sends) in _sends.ToList())
        {
            sends.RemoveAll(sent => now - sent >= SendWindow);
            if (sends.Count == 0)
            {
                _sends.Remove(email);
            }
        }
    }
}

/// <summary>The answer of <see cref="SetupPendingStore.TakeIfCodeMatches"/>.</summary>
public enum SetupCodeCheck
{
    /// <summary>The code is right; the pending setup is returned and taken out of the store.</summary>
    Matches,

    /// <summary>No code was sent to this e-mail, or it expired.</summary>
    NoCode,

    /// <summary>A wrong code, tries left.</summary>
    Wrong,

    /// <summary>The wrong codes used up the tries; the code is gone.</summary>
    TooManyAttempts
}

/// <summary>The setup the wizard collected, validated, ready to be created once the owner has entered the code.</summary>
public sealed class SetupPending
{
    public required string Email { get; init; }
    public required string PasswordHash { get; init; }
    public required string OrganizationName { get; init; }
    public string? Ico { get; init; }
    public string? Street { get; init; }
    public string? City { get; init; }
    public string? PostalCode { get; init; }

    public required string SmtpHost { get; init; }
    public required int SmtpPort { get; init; }
    public required OwnSmtpSecurity SmtpSecurity { get; init; }
    public string? SmtpUsername { get; init; }

    /// <summary>The SMTP password as the cipher text of <c>ISecretProtector</c>; null when the server needs no login.</summary>
    public string? SmtpPasswordCipher { get; init; }
    public required string FromEmail { get; init; }
    public string? FromName { get; init; }

    public required byte[] CodeHash { get; init; }
    public required DateTime ExpiresAt { get; init; }

    /// <summary>Wrong codes still allowed; changed only by <see cref="SetupPendingStore"/> under its lock.</summary>
    public int AttemptsLeft { get; set; } = SetupPendingStore.MaxAttempts;
}
