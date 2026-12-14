using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;

namespace Tabormat.Infrastructure.Backups;

/// <summary>
/// The one-time links to download a backup (<c>GET api/backups/download/{token}</c>): a token of 256 random bits lives <see cref="Lifetime"/>, opens once and
/// opens only what it was issued for. Only the SHA-256 of the token is kept, and only in the memory of the process: the API runs in one instance, and a restart
/// that forgets the links costs the owner one more password. A user holds at most <see cref="MaxLivePerUser"/> live links; a new one pushes the oldest out.
/// A used link is remembered until its expiry, so a download that sent nothing (another backup in progress) can give it back (<see cref="Return"/>).
/// </summary>
public sealed class BackupDownloadTokenStore(TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    public const int MaxLivePerUser = 3;

    /// <summary>The prefix of a token, so a scanner of leaked secrets knows it (the other secrets of Tabormat have <c>tmat…_</c> too).</summary>
    public const string Prefix = "tmatb_";

    private readonly Lock _lock = new();
    private readonly Dictionary<string, Entry> _byHash = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Entry> _used = new(StringComparer.Ordinal);

    public (string Token, DateTime ExpiresAt) Issue(BackupDownloadGrant grant)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var token = OAuthTokens.NewToken(Prefix);
        var expiresAt = now + Lifetime;
        lock (_lock)
        {
            RemoveExpired(now);
            var ofUser = _byHash.Where(pair => pair.Value.Grant.UserId == grant.UserId).OrderBy(pair => pair.Value.IssuedAt).ToList();
            foreach (var (hash, _) in ofUser.Take(Math.Max(0, ofUser.Count - MaxLivePerUser + 1)))
            {
                _byHash.Remove(hash);
            }

            _byHash[OAuthTokens.Hash(token)] = new Entry(grant, now, expiresAt);
        }

        return (token, expiresAt);
    }

    /// <summary>The grant of <paramref name="token"/>, removed by this call; null for a token of another shape, unknown, used or expired.</summary>
    public BackupDownloadGrant? Consume(string? token)
    {
        if (!HasShape(token))
        {
            return null;
        }

        var now = time.GetUtcNow().UtcDateTime;
        lock (_lock)
        {
            RemoveExpired(now);
            var hash = OAuthTokens.Hash(token!);
            if (!_byHash.Remove(hash, out var entry))
            {
                return null;
            }

            _used[hash] = entry;
            return entry.Grant;
        }
    }

    /// <summary>
    /// Gives back a link that <see cref="Consume"/> used up for a download that sent nothing: it opens again until its original expiry. Nothing for a link
    /// that was not used up or has expired since.
    /// </summary>
    public void Return(string? token)
    {
        if (!HasShape(token))
        {
            return;
        }

        var now = time.GetUtcNow().UtcDateTime;
        lock (_lock)
        {
            RemoveExpired(now);
            var hash = OAuthTokens.Hash(token!);
            if (_used.Remove(hash, out var entry))
            {
                _byHash[hash] = entry;
            }
        }
    }

    private void RemoveExpired(DateTime now)
    {
        foreach (var links in new[] { _byHash, _used })
        {
            foreach (var hash in links.Where(pair => pair.Value.ExpiresAt <= now).Select(pair => pair.Key).ToList())
            {
                links.Remove(hash);
            }
        }
    }

    private static bool HasShape(string? token) =>
        token is not null && token.Length == Prefix.Length + OAuthTokens.SecretLength && token.StartsWith(Prefix, StringComparison.Ordinal)
        && token.AsSpan(Prefix.Length).IndexOfAnyExcept(Base64UrlChars) < 0;

    private static readonly System.Buffers.SearchValues<char> Base64UrlChars =
        System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_");

    private sealed record Entry(BackupDownloadGrant Grant, DateTime IssuedAt, DateTime ExpiresAt);
}
