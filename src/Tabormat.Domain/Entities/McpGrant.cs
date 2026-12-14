using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

/// <summary>
/// What a user allowed one AI client to do with the account (D-108): the consent, the base of every token issued from it. The role and the security
/// stamp of the user are kept from the moment of the consent: a grant stops working (and is revoked) when either changes (a password change or reset,
/// another role) or when the account is deleted. It ends by revocation, by the user disconnecting the client, after 30 days without use, which is the life
/// of a refresh token, or <see cref="AbsoluteLifetime"/> (180 days) after the consent whatever its use: a grant is alive only while it holds a refresh token or
/// an access token that is not spent and not expired (<see cref="IsLiveAt"/>), and no token outlives the end of the grant.
/// </summary>
public class McpGrant
{
    /// <summary>A grant not used for this long is dead: the refresh token of its last use has expired (<see cref="McpToken.RefreshLifetime"/>).</summary>
    public static readonly TimeSpan IdleLifetime = McpToken.RefreshLifetime;

    /// <summary>
    /// A grant ends this long after the consent, however busily it is used (D-119, B-347 b): a connection that is renewed every day would otherwise live as long as
    /// nobody notices it. After it the application has to be connected again, which asks the user once more.
    /// </summary>
    public static readonly TimeSpan AbsoluteLifetime = TimeSpan.FromDays(180);

    /// <summary>The moment a grant consented to at <paramref name="createdAt"/> ends for good.</summary>
    public static DateTime EndOf(DateTime createdAt) => createdAt + AbsoluteLifetime;

    /// <summary>
    /// The grant is a live connection at <paramref name="now"/>: not revoked and holding a refresh or an access token that is neither spent nor expired. A grant
    /// that only has an authorization code (the user approved and the client has not exchanged it yet) is not a connection yet, and a grant whose last token
    /// has expired is a dead one the user has nothing to disconnect; nor is one that has reached <see cref="AbsoluteLifetime"/>.
    /// </summary>
    public static System.Linq.Expressions.Expression<Func<McpGrant, bool>> IsLiveAt(DateTime now)
    {
        var oldestLive = now - AbsoluteLifetime;
        return g => g.RevokedAt == null
                    && g.CreatedAt > oldestLive
                    && g.Tokens.Any(t => t.Type != McpTokenType.Code && t.ConsumedAt == null && t.ExpiresAt > now);
    }

    public const int RevokedReasonMaxLength = 40;

    /// <summary>The reason of a revocation caused by the user: the role or the security stamp is not the one of the consent, or the account is deleted.</summary>
    public const string AccountChangedReason = "account_changed";

    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public User User { get; set; } = null!;

    public string ClientId { get; set; } = string.Empty;

    public OAuthClient Client { get; set; } = null!;

    /// <summary>
    /// The longest host kept in the snapshot of a grant (<see cref="ClientIdHost"/>, <see cref="ReturnHost"/>): a host name is at most 253 characters, and one
    /// that does not fit is cut, never refused (the consent is what matters, the snapshot only says what it was).
    /// </summary>
    public const int HostMaxLength = 255;

    /// <summary>
    /// The name of the application as the user saw it when consenting (D-120, B-370). A client known by a metadata document may later rename itself, so the list of
    /// connected applications, the e-mail about the connection and the audit of the actions say what the user approved, not what the client calls itself today.
    /// </summary>
    public string ClientName { get; set; } = string.Empty;

    /// <summary>How the client was known when consenting: it registered itself (<see cref="OAuthClientSource.Dcr"/>) or by a metadata document (<see cref="OAuthClientSource.Cimd"/>).</summary>
    public OAuthClientSource ClientSource { get; set; }

    /// <summary>The host of the metadata document the client was known by when consenting; null for a client that registered itself.</summary>
    public string? ClientIdHost { get; set; }

    /// <summary>
    /// The client was a verified vendor when consenting (its metadata document was at a host of <c>Mcp:VerifiedClientHosts</c> at that time). A later change of the
    /// list does not make a connection that was consented to as unverified a verified one, or the other way round.
    /// </summary>
    public bool VerifiedVendor { get; set; }

    /// <summary>The host the code of the consent was sent to (the host of the redirect address of that very authorization, not of every address the client has registered).</summary>
    public string ReturnHost { get; set; } = string.Empty;

    /// <summary>The scopes granted, separated by a space (<c>tabormat.read</c>, or <c>tabormat.read tabormat.write</c>).</summary>
    public string Scopes { get; set; } = string.Empty;

    /// <summary>The role of the user when consenting (the claim of every token of the grant).</summary>
    public UserRole Role { get; set; }

    /// <summary>The <see cref="Domain.Entities.User.SecurityStamp"/> when consenting; a different current one kills the grant.</summary>
    public Guid SecurityStamp { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>The last time a token of the grant was used or refreshed (updated at most once in a few minutes); null = never.</summary>
    public DateTime? LastUsedAt { get; set; }

    public DateTime? RevokedAt { get; set; }

    /// <summary>Why it was revoked (<c>user</c>, <c>client</c>, <c>code_reuse</c>, <c>refresh_reuse</c>, <c>account_changed</c>, <c>replaced</c>, <c>limit</c>); never a value of a token.</summary>
    public string? RevokedReason { get; set; }

    public List<McpToken> Tokens { get; set; } = [];
}
