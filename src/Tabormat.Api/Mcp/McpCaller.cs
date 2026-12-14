using System.Security.Claims;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Mcp;

/// <summary>
/// Who a tool acts for (D-108, D-113): the user and the role the grant was given for, read from the claims the scheme set (never from an argument of the
/// call, so a model cannot name another user). The services take <c>(userId, isAdmin[, role])</c> and check ownership themselves; this is where those three
/// values come from, in one place.
/// </summary>
/// <param name="UserId">The user the connection acts for.</param>
/// <param name="Role">The role of the user as it was when the grant was given (a changed role revokes the grant).</param>
/// <param name="GrantId">The grant of the connection; null only where a test builds a caller by hand.</param>
public sealed record McpCaller(Guid UserId, UserRole Role, Guid? GrantId)
{
    public bool IsAdmin => Role == UserRole.Admin;

    /// <summary>The role as the services of the application take it (<c>userRole</c> of the application documents, the child, the guardians).</summary>
    public string RoleName => Role.ToString();

    /// <summary>The caller of a request, or null when the principal has no user or no known role (a tool then answers <see cref="McpToolResult.NoUserText"/>).</summary>
    public static McpCaller? From(ClaimsPrincipal user) =>
        McpPrincipal.UserIdOf(user) is { } userId && McpPrincipal.RoleOf(user) is { } role
            ? new McpCaller(userId, role, McpPrincipal.GrantIdOf(user))
            : null;
}
