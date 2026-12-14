using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

/// <summary>
/// One opaque credential of an <see cref="McpGrant"/> (D-108): the authorization code (60 seconds, once), the access token (60 minutes) and the refresh
/// token (30 days, rotated on every use). Only the SHA-256 of the value is stored; the value itself leaves the server once, in the response.
/// A token is valid while it is not expired or consumed and its grant is not revoked (revocation lives on the grant).
/// </summary>
public class McpToken
{
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan AccessLifetime = TimeSpan.FromMinutes(60);
    public static readonly TimeSpan RefreshLifetime = TimeSpan.FromDays(30);

    public Guid Id { get; set; }

    public Guid GrantId { get; set; }

    public McpGrant Grant { get; set; } = null!;

    public McpTokenType Type { get; set; }

    /// <summary>SHA-256 of the token value, hexadecimal (64 characters).</summary>
    public string TokenHash { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    public DateTime ExpiresAt { get; set; }

    /// <summary>When a code was exchanged or a refresh token rotated; null = unused. Set by one conditional update, so it happens once.</summary>
    public DateTime? ConsumedAt { get; set; }

    /// <summary>The redirect address of the authorization (codes only); the exchange must present exactly this one.</summary>
    public string? RedirectUri { get; set; }

    /// <summary>The PKCE challenge of the authorization (codes only); the exchange must present the verifier that makes it.</summary>
    public string? CodeChallenge { get; set; }
}
