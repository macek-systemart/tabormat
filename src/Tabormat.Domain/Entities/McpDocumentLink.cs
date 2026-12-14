using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

/// <summary>
/// A short-lived link to a document Tabormat generated (D-108, D-113): the way an AI client gives its user a file without the MCP server ever handing out the
/// bytes (the answer of a tool is text a model reads). The link is the address <c>GET api/mcp/links/{token}</c>; the token is 256 random bits behind a prefix and
/// only its SHA-256 is stored. It is tied to the document (<see cref="Kind"/>, <see cref="TargetId"/>), to the user and to the grant it was issued under, lives
/// <see cref="Lifetime"/> and is checked again when it is used: the user must still be allowed to read the document and the grant must still be live, so a link
/// outlives neither the connection nor the access of the user.
/// </summary>
public class McpDocumentLink
{
    /// <summary>The validity of a link: long enough to open it, short enough to be worth little if it leaks.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    public Guid Id { get; set; }

    /// <summary>SHA-256 of the token, hexadecimal (64 characters).</summary>
    public string TokenHash { get; set; } = string.Empty;

    public Guid GrantId { get; set; }

    public McpGrant Grant { get; set; } = null!;

    public Guid UserId { get; set; }

    public McpDocumentKind Kind { get; set; }

    public Guid TargetId { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime ExpiresAt { get; set; }

    /// <summary>How many times the link has been opened (D-114): the link works for a few openings, not for as many as somebody who got hold of it likes.</summary>
    public int Opens { get; set; }
}
