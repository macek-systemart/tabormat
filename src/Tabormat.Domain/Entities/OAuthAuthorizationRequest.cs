namespace Tabormat.Domain.Entities;

/// <summary>
/// A pending authorization (<c>GET /oauth/authorize</c>) waiting for the consent of a signed-in user in the SPA (D-108). The id is the only tie between
/// the authorization and the SPA: 256 random bits, valid 10 minutes, usable once. Only its SHA-256 is stored, so a database copy cannot approve anything.
/// </summary>
public class OAuthAuthorizationRequest
{
    /// <summary>The longest <c>state</c> a client may send (it is echoed back); more is refused before anything is stored.</summary>
    public const int StateMaxLength = 512;

    /// <summary>The longest <c>redirect_uri</c> and <c>scope</c> that reach the database.</summary>
    public const int RedirectUriMaxLength = 2048;

    public const int ScopesMaxLength = 200;

    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    public Guid Id { get; set; }

    /// <summary>SHA-256 of the request id, hexadecimal.</summary>
    public string IdHash { get; set; } = string.Empty;

    public string ClientId { get; set; } = string.Empty;

    public OAuthClient Client { get; set; } = null!;

    public string RedirectUri { get; set; } = string.Empty;

    public string? State { get; set; }

    public string CodeChallenge { get; set; } = string.Empty;

    /// <summary>The scopes the client asked for, separated by a space (<c>offline_access</c> is dropped, an empty request is <c>tabormat.read</c>).</summary>
    public string Scopes { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    public DateTime ExpiresAt { get; set; }

    /// <summary>
    /// The user who opened the request first (D-120, B-371), null until somebody does. The id of the request is a secret in the address of the page, but whoever holds
    /// it (a link that was forwarded, a shared screen) could otherwise open it as one user and decide it as another, so the first signed-in user to touch it
    /// owns it (one conditional update) and nobody else can read, approve or deny it: to anyone else it does not exist.
    /// </summary>
    public Guid? UserId { get; set; }

    public User? User { get; set; }

    /// <summary>When the user approved or denied it; null = still waiting. Set by one conditional update, so a request is decided once.</summary>
    public DateTime? ConsumedAt { get; set; }
}
