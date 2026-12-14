using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Interfaces;

/// <summary>What the MCP server knows about the caller after an access token is accepted (the claims of its principal).</summary>
public sealed record McpAccessTokenInfo(Guid UserId, UserRole Role, Guid GrantId, string ClientId, string[] Scopes);

/// <summary>
/// What became of a presented access token: <see cref="Valid"/>; <see cref="Unknown"/> (no such token, which is what a guess looks like); or
/// <see cref="Rejected"/> (a token the server issued that does not work any more: expired, or its grant ended). The two refusals are told apart because only
/// the first is a sign of somebody trying tokens: an expired token before a refresh is routine, from the shared addresses of a vendor.
/// </summary>
public enum McpTokenStatus
{
    Valid,
    Unknown,
    Rejected
}

public readonly record struct McpTokenCheck(McpTokenStatus Status, McpAccessTokenInfo? Info);

/// <summary>
/// The grants of the OAuth sign-in of the MCP server (D-108): the validation of an access token on every MCP request, and what the user sees and does with
/// the connected applications (the list and the disconnection, for the tab of the AI assistant). The controllers and the authentication scheme of the MCP
/// server depend on this interface, not on the implementation in the infrastructure.
/// </summary>
public interface IMcpGrantService
{
    /// <summary>
    /// Validates the access token of an MCP request: of the right shape, known, an access token, not expired, of a grant that is live, whose user is not
    /// deleted and still has the role and the security stamp the grant was given with. A grant whose user no longer matches is revoked, not only refused.
    /// </summary>
    Task<McpTokenCheck> ValidateAccessTokenAsync(string token, CancellationToken cancellationToken);

    /// <summary>The live connections of the user (only the user's own): application, access, since when, last used.</summary>
    Task<IReadOnlyList<McpGrantResponse>> ListAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Disconnects an application: revokes the grant and with it every token. Another user's or a missing grant answers 404, identically.</summary>
    Task<(string? Error, int StatusCode)> DisconnectAsync(Guid userId, Guid grantId, CancellationToken cancellationToken);
}
