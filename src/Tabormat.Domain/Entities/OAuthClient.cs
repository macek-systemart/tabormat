using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

/// <summary>
/// An OAuth client of the MCP server (D-108): an AI application (Claude, ChatGPT, Claude Code, an inspector) that asks a user for access.
/// Always a public client (PKCE, no secret). The <see cref="ClientId"/> is generated for a dynamic registration and is the https address of the
/// client ID metadata document for <see cref="OAuthClientSource.Cimd"/>, whose content is kept here for 24 hours (<see cref="MetadataFetchedAt"/>).
/// </summary>
public class OAuthClient
{
    /// <summary>The longest <see cref="ClientId"/> (an https address of a metadata document included); longer values never reach the database.</summary>
    public const int ClientIdMaxLength = 512;

    public const int NameMaxLength = 100;

    public const int UriMaxLength = 512;

    public string ClientId { get; set; } = string.Empty;

    public OAuthClientSource Source { get; set; }

    /// <summary>The name the user sees on the consent screen; cleaned of control characters, at most <see cref="NameMaxLength"/>.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The home page of the client (<c>client_uri</c>) when it gave a valid https one; shown to the user, never fetched.</summary>
    public string? ClientUri { get; set; }

    /// <summary>The redirect addresses of the client, every one from the allowlist; the redirect of an authorization must equal one of them.</summary>
    public string[] RedirectUris { get; set; } = [];

    /// <summary>When the metadata document was downloaded last (CIMD only); older than 24 hours it is downloaded again.</summary>
    public DateTime? MetadataFetchedAt { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>Last time a token of the client was exchanged, refreshed or used (not an authorization request, which anybody can make); null = never used.</summary>
    public DateTime? LastUsedAt { get; set; }
}
