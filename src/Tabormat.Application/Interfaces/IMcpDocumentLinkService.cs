using Tabormat.Shared.Enums;

namespace Tabormat.Application.Interfaces;

/// <summary>A document an anonymous request fetched with a valid link.</summary>
public sealed record McpDocumentFile(byte[] Content, string FileName, string ContentType);

/// <summary>
/// The short-lived signed links to documents Tabormat generates (D-108, D-113). A link is how an AI client hands a file to its user without the MCP server
/// returning the bytes (the result of a tool is text a model reads): a token that opens exactly one document for <c>McpDocumentLink.Lifetime</c>, for the user and
/// the grant it was issued to. Only documents Tabormat itself generates have one (a generated invoice, the poster of an event);
/// a file somebody uploaded never does.
/// </summary>
public interface IMcpDocumentLinkService
{
    /// <summary>
    /// Issues a link to the document if the user may read it and it is one Tabormat generates: <c>Token</c> (the secret, shown once, only its hash is kept) and when
    /// it expires. The answer for a document the user may not read is the same as for one that does not exist.
    /// </summary>
    Task<(string? Token, DateTime ExpiresAt, string? Error, int StatusCode)> IssueAsync(
        Guid grantId, Guid userId, bool isAdmin, McpDocumentKind kind, Guid targetId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The document a token opens. The link must exist and be unexpired, its grant live and its user still the one the grant was given to with the same role,
    /// and the user must still be allowed to read the document: every check is made again here, so a link outlives neither the connection nor the access. Any
    /// failure is the same <c>404</c>: nobody learns whether a token existed, expired or was revoked.
    /// </summary>
    Task<(McpDocumentFile? File, string? Error, int StatusCode)> OpenAsync(string token, CancellationToken cancellationToken = default);
}
