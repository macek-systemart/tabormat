using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Tabormat.Application.Settings;

namespace Tabormat.Api.Mcp;

/// <summary>
/// What a preview token of a bulk action is bound to (D-120, R4): the tool, the user and the grant of the call, the arguments of the call in a normal form (the lists of ids sorted,
/// the enums by name, no <c>dryRun</c> and no <c>previewToken</c>) and the things the preview said it would change. A token made for one binding is worth nothing for another: another
/// argument, another user or grant, another tool, or another set of things the preview would change (the state moved between the preview and the call) all fail the check.
/// </summary>
public sealed class McpPreviewBinding
{
    private readonly SortedDictionary<string, string> _arguments = new(StringComparer.Ordinal);
    private readonly string _tool;
    private readonly Guid _userId;
    private readonly Guid _grantId;
    private string _wouldApply = "";

    private McpPreviewBinding(string tool, McpCaller caller)
    {
        _tool = tool;
        _userId = caller.UserId;
        _grantId = caller.GrantId ?? Guid.Empty;
    }

    public static McpPreviewBinding For(string tool, McpCaller caller) => new(tool, caller);

    /// <summary>An argument of the call. A <c>null</c> and an empty text are two things; ids, enums and dates have one spelling each.</summary>
    public McpPreviewBinding Add(string name, object? value)
    {
        _arguments[name] = value switch
        {
            null => "~",
            string text => "s" + text,
            Guid id => "g" + id.ToString("D"),
            bool flag => flag ? "b1" : "b0",
            DateTime moment => "t" + moment.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            Enum member => "e" + member,
            IFormattable number => "n" + number.ToString(null, CultureInfo.InvariantCulture),
            _ => throw new ArgumentException($"A preview cannot be bound to {value.GetType().Name}.", nameof(value)),
        };
        return this;
    }

    /// <summary>A list of ids of the call: the same ids in any order and with repeats are one list. <c>null</c> (no list) and an empty one differ.</summary>
    public McpPreviewBinding AddIds(string name, IEnumerable<Guid>? ids)
    {
        _arguments[name] = ids is null ? "~" : "l" + Fingerprint(ids);
        return this;
    }

    /// <summary>What the preview said the real call would change: the one thing the caller cannot choose, the server finds it out again for every call.</summary>
    public McpPreviewBinding WouldApply(IEnumerable<Guid> ids)
    {
        _wouldApply = Fingerprint(ids);
        return this;
    }

    internal byte[] Canonical()
    {
        var text = new StringBuilder();
        Field(text, _tool);
        Field(text, _userId.ToString("D"));
        Field(text, _grantId.ToString("D"));
        foreach (var (name, value) in _arguments)
        {
            Field(text, name);
            Field(text, value);
        }

        Field(text, "would-apply");
        Field(text, _wouldApply);
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    // Length first, so that no two different bindings can spell the same text ("ab" + "c" is not "a" + "bc").
    private static void Field(StringBuilder text, string value) => text.Append(value.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(value).Append(';');

    private static string Fingerprint(IEnumerable<Guid> ids)
    {
        var sorted = ids.Distinct().Select(id => id.ToString("D")).Order(StringComparer.Ordinal).ToList();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('|', sorted)))) + "/" + sorted.Count.ToString(CultureInfo.InvariantCulture);
    }
}

/// <summary>What a check of a preview token found.</summary>
public enum McpPreviewCheck
{
    /// <summary>The token was made by this server for exactly this binding and has not run out.</summary>
    Valid,

    /// <summary>The call brought no token.</summary>
    Missing,

    /// <summary>The token is genuine for this binding but it ran out.</summary>
    Expired,

    /// <summary>The token is genuine for this binding but a call has already used it (S6): a preview is one real call, not many.</summary>
    Used,

    /// <summary>Not a token of this server, or one made for another binding (another argument, user, grant, tool, or another outcome of the preview).</summary>
    Invalid,
}

/// <summary>
/// The token a preview of a bulk action hands out and the real call must bring back (D-120, R4): an HMAC over <see cref="McpPreviewBinding"/> and the moment it runs out, nothing is stored,
/// so any instance of the API can check what another made. The key is derived (HKDF-SHA256, a label of its own) from the secret that signs the JWT of the application, so it needs no
/// setting of its own, and a token is of no use anywhere else the same secret is used. It lives <see cref="Lifetime"/>. What it proves is that the call is the one the
/// organizer was shown, and it is good for ONE real call (D-120, second correction round, S6): <see cref="Claim"/> takes it before the call runs, atomically, so two calls that bring the same
/// token (a replay, or two at once) cannot both run, and gives it back (<c>release</c>) only to a call that was refused before it did anything; a call that fails while it runs keeps it used, because
/// what it did before it failed is not known. What has been claimed is kept in the memory of this
/// instance until the token would run out anyway (nothing else is stored), so the guarantee holds for one instance of the API: a second instance, or a restart within <see cref="Lifetime"/>,
/// does not know what the first took (docs/ARCHITECTURE.md §9, D-120). The budget of e-mails remains the limit for that case.
/// </summary>
public sealed class McpPreviewToken
{
    /// <summary>The label that makes the key of the tokens a key of its own: with another label the same secret gives an unrelated key.</summary>
    public const string KeyLabel = "tabormat/mcp/preview-token/v1";

    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private const byte Version = 1;
    private const int MacLength = 32;
    private const int HeaderLength = 1 + sizeof(long);

    private readonly byte[] _key;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<string, long> _claimed = new(StringComparer.Ordinal);

    public McpPreviewToken(IOptions<JwtSettings> jwt, TimeProvider time)
    {
        _key = HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(jwt.Value.SecretKey), 32, salt: [], info: Encoding.UTF8.GetBytes(KeyLabel));
        _time = time;
    }

    public (string Token, DateTimeOffset ExpiresAt) Issue(McpPreviewBinding binding)
    {
        var expiresAt = _time.GetUtcNow() + Lifetime;
        var token = new byte[HeaderLength + MacLength];
        token[0] = Version;
        BinaryPrimitives.WriteInt64BigEndian(token.AsSpan(1, sizeof(long)), expiresAt.ToUnixTimeSeconds());
        Mac(token.AsSpan(0, HeaderLength), binding).CopyTo(token.AsSpan(HeaderLength));
        return (Base64Url(token), DateTimeOffset.FromUnixTimeSeconds(expiresAt.ToUnixTimeSeconds()));
    }

    public McpPreviewCheck Check(string? token, McpPreviewBinding binding) => CheckAt(token, binding, _time.GetUtcNow());

    private McpPreviewCheck CheckAt(string? token, McpPreviewBinding binding, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return McpPreviewCheck.Missing;
        }

        var bytes = FromBase64Url(token.Trim());
        if (bytes is not { Length: HeaderLength + MacLength } || bytes[0] != Version)
        {
            return McpPreviewCheck.Invalid;
        }

        var expected = Mac(bytes.AsSpan(0, HeaderLength), binding);
        if (!CryptographicOperations.FixedTimeEquals(expected, bytes.AsSpan(HeaderLength)))
        {
            return McpPreviewCheck.Invalid;
        }

        var expiresAt = BinaryPrimitives.ReadInt64BigEndian(bytes.AsSpan(1, sizeof(long)));
        return now.ToUnixTimeSeconds() >= expiresAt ? McpPreviewCheck.Expired : McpPreviewCheck.Valid;
    }

    /// <summary>
    /// <see cref="Check"/> and, when the token is valid, takes it: a second claim of the same token is <see cref="McpPreviewCheck.Used"/> until the token runs out. The taking is one atomic
    /// step, so of any number of calls that bring the token at the same moment exactly one gets <see cref="McpPreviewCheck.Valid"/>. <paramref name="release"/> (set only for a valid one) gives
    /// the token back, for a call that was refused before it did anything (the budget of e-mails, <see cref="McpAudit.ReleaseClaimedPreview"/>); nothing that ran gets it back. The clock is
    /// read once: the check and the removal of the claims that ran out judge by the same moment, so a claim is never dropped between the two while its token still reads as valid.
    /// </summary>
    public McpPreviewCheck Claim(string? token, McpPreviewBinding binding, out Action? release)
    {
        release = null;
        var moment = _time.GetUtcNow();
        var check = CheckAt(token, binding, moment);
        if (check != McpPreviewCheck.Valid)
        {
            return check;
        }

        // The MAC is what identifies the token: the same binding in the same second is the same token, which is also one use.
        var bytes = FromBase64Url(token!.Trim())!;
        var key = Convert.ToHexString(bytes.AsSpan(HeaderLength));
        var now = moment.ToUnixTimeSeconds();
        foreach (var (claimedKey, expiresAt) in _claimed)
        {
            if (expiresAt < now)
            {
                _claimed.TryRemove(claimedKey, out _);
            }
        }

        if (!_claimed.TryAdd(key, BinaryPrimitives.ReadInt64BigEndian(bytes.AsSpan(1, sizeof(long)))))
        {
            return McpPreviewCheck.Used;
        }

        release = () => _claimed.TryRemove(key, out _);
        return McpPreviewCheck.Valid;
    }

    private byte[] Mac(ReadOnlySpan<byte> header, McpPreviewBinding binding)
    {
        using var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, _key);
        hmac.AppendData(header);
        hmac.AppendData(binding.Canonical());
        return hmac.GetHashAndReset();
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[]? FromBase64Url(string text)
    {
        var padded = text.Replace('-', '+').Replace('_', '/');
        padded = padded.PadRight(padded.Length + ((4 - padded.Length % 4) % 4), '=');
        try
        {
            return Convert.FromBase64String(padded);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
