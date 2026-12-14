using System.ComponentModel;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Mcp.Tools;

/// <summary>Who an AI application acts for (what <c>get_current_user</c> answers).</summary>
/// <param name="Role">Organizer, Parent or Admin.</param>
/// <param name="Email">The sign-in e-mail of the user.</param>
/// <param name="OrganizationName">The name of the organization of an organizer; null for a parent and an administrator.</param>
/// <param name="Access">What the user allowed this connection: read, or write (which includes read).</param>
/// <param name="Scopes">The OAuth scopes of the connection.</param>
public sealed record CurrentUserInfo(string Role, string Email, string? OrganizationName, string Access, string[] Scopes);

/// <summary>
/// The tools about the connection itself (D-108, stage M1). Every tool of the MCP server names its policy with <c>[Authorize]</c> (a test enforces it) and
/// states its hints explicitly (read only, idempotent, not destructive, closed world), because a client decides from them whether to ask the user before a
/// call. The tools of the camps, the applications and the rest come with the later stages; this one is what an AI client asks first and what proves
/// that the connection works. A tool returns a <see cref="CallToolResult"/> built by <see cref="McpToolResult"/> (its output schema is declared with
/// <c>OutputSchemaType</c>), so what goes wrong reaches the model as a Czech text the service wrote, not as the English "An error occurred invoking" of the SDK.
/// </summary>
[McpServerToolType]
public sealed class AccountTools(IAuthService authService)
{
    [McpServerTool(Name = "get_current_user", Title = "Přihlášený uživatel", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(CurrentUserInfo))]
    [Description("Returns who this connection acts for in Tabormat (a platform for organizers of children's camps and events): the role, the sign-in e-mail, "
        + "the name of the organization (organizers only) and the access the user granted to this application (read or write)." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    public async Task<CallToolResult> GetCurrentUser(ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        if (McpPrincipal.UserIdOf(user) is not { } userId)
        {
            return McpToolResult.Error(McpToolResult.NoUserText);
        }

        var (response, error, statusCode) = await authService.GetCurrentUserAsync(userId, cancellationToken);
        if (response is null)
        {
            return McpToolResult.Failure(error, statusCode);
        }

        var scopes = McpPrincipal.ScopesOf(user);
        return McpToolResult.Ok(new CurrentUserInfo(
            response.Role.ToString(),
            response.Email,
            response.OrganizerName,
            McpScopes.AccessOf(scopes) == McpAccess.Write ? "write" : "read",
            scopes));
    }
}
