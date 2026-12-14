using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Tabormat.Application.Security;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Mcp;

/// <summary>Names of the authentication of the MCP server (D-108): its own scheme (an opaque token, never the JWT of the SPA) and the claims of its principal.</summary>
public static class McpAuth
{
    public const string Scheme = "McpBearer";

    public const string ScopeClaim = "scope";
    public const string ClientIdClaim = "client_id";
    public const string GrantIdClaim = "grant_id";

    /// <summary><c>HttpContext.Items</c> key: the scope a refused request needed (set by the guard, read by the scheme when it answers 403).</summary>
    public const string RequiredScopeItem = "Mcp.RequiredScope";

    /// <summary><c>HttpContext.Items</c> key: the RFC 6750 error of a refused token (set by the scheme when it fails, read when it challenges).</summary>
    public const string AuthErrorItem = "Mcp.AuthError";

    /// <summary>
    /// <c>HttpContext.Items</c> key: the <see cref="TimeSpan"/> to wait, set by the scheme when the network has used up its budget of failing tokens
    /// (<c>Mcp:FailedAuthPerNetworkPerMinute</c>); the challenge then answers 429 with <c>Retry-After</c> instead of 401.
    /// </summary>
    public const string RateLimitedItem = "Mcp.RateLimited";
}

/// <summary>
/// The policies of the MCP tools. Each one runs on the MCP scheme only, so a JWT of the SPA is never a credential of <c>/mcp</c> (and an MCP token never
/// one of <c>/api</c>, where the JWT scheme is the only one). The role policies name their role exactly: a user of the role <c>Admin</c> (no instance creates
/// one) does not get the tools of an organizer through MCP.
/// <para>
/// <b>How a tool names its policies:</b> exactly one <i>scope</i> policy (<see cref="Read"/> or <see cref="Write"/>: what the user allowed the application)
/// and at most one <i>role</i> policy (<see cref="Parent"/>, <see cref="Organizer"/>, <see cref="ParentOrOrganizer"/>: whose tool it is), each as its own
/// <c>[Authorize]</c>; the SDK requires all of them. A test walks every registered tool and holds it to this rule, so a tool cannot be added that is open to
/// every role or whose write hint disagrees with its policy.
/// </para>
/// </summary>
public static class McpPolicies
{
    public const string Read = "McpRead";
    public const string Write = "McpWrite";
    public const string Parent = "McpParent";
    public const string Organizer = "McpOrganizer";

    /// <summary>
    /// A parent or an organizer (D-113): the one role policy of the tools that read what both sides of an application see (the child, the guardians, the
    /// documents). A tool may carry only one role policy, so the two roles cannot be stated by two of them.
    /// </summary>
    public const string ParentOrOrganizer = "McpParentOrOrganizer";

    /// <summary>The policies of the scope kind; every tool carries exactly one.</summary>
    public static readonly IReadOnlySet<string> ScopePolicies = new HashSet<string>(StringComparer.Ordinal) { Read, Write };

    /// <summary>The policies of the role kind; a tool carries at most one.</summary>
    public static readonly IReadOnlySet<string> RolePolicies = new HashSet<string>(StringComparer.Ordinal) { Parent, Organizer, ParentOrOrganizer };

    /// <summary>
    /// A tool writes when it carries <see cref="Write"/>, alone or together with a role policy: the one rule the scope guard, the write budget and the tests
    /// share. (A tool that carried the write policy among others and was not counted as a write tool would be a write the budget never sees.)
    /// </summary>
    public static bool IsWrite(IEnumerable<object>? toolMetadata) =>
        toolMetadata?.OfType<IAuthorizeData>().Any(data => data.Policy == Write) == true;

    public static void Configure(AuthorizationOptions options)
    {
        options.AddPolicy(Read, policy => policy.AddAuthenticationSchemes(McpAuth.Scheme).RequireAuthenticatedUser()
            .RequireAssertion(context => McpPrincipal.HasScope(context.User, McpScopes.Read)));
        options.AddPolicy(Write, policy => policy.AddAuthenticationSchemes(McpAuth.Scheme).RequireAuthenticatedUser()
            .RequireAssertion(context => McpPrincipal.HasScope(context.User, McpScopes.Write)));
        options.AddPolicy(Parent, policy => policy.AddAuthenticationSchemes(McpAuth.Scheme).RequireAuthenticatedUser()
            .RequireRole(UserRole.Parent.ToString()));
        options.AddPolicy(Organizer, policy => policy.AddAuthenticationSchemes(McpAuth.Scheme).RequireAuthenticatedUser()
            .RequireRole(UserRole.Organizer.ToString()));
        options.AddPolicy(ParentOrOrganizer, policy => policy.AddAuthenticationSchemes(McpAuth.Scheme).RequireAuthenticatedUser()
            .RequireRole(UserRole.Parent.ToString(), UserRole.Organizer.ToString()));
    }
}

/// <summary>What the principal of an MCP request says (claims set by <see cref="McpBearerHandler"/> from the grant).</summary>
public static class McpPrincipal
{
    public static string[] ScopesOf(ClaimsPrincipal user) => [.. user.FindAll(McpAuth.ScopeClaim).Select(claim => claim.Value)];

    /// <summary>The principal holds the scope; the write scope includes the read scope.</summary>
    public static bool HasScope(ClaimsPrincipal user, string scope) => McpScopes.Has(ScopesOf(user), scope);

    public static Guid? GrantIdOf(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(McpAuth.GrantIdClaim), out var grantId) ? grantId : null;

    /// <summary>The user the connection acts for (the <c>NameIdentifier</c> the scheme set from the grant); null when the principal has none.</summary>
    public static Guid? UserIdOf(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ? userId : null;

    /// <summary>The role of the user as it was when the grant was given (a changed role revokes the grant); null when the claim is missing or unknown.</summary>
    public static UserRole? RoleOf(ClaimsPrincipal user) =>
        Enum.TryParse<UserRole>(user.FindFirstValue(ClaimTypes.Role), out var role) && Enum.IsDefined(role) ? role : null;

    public static bool IsAdmin(ClaimsPrincipal user) => RoleOf(user) == UserRole.Admin;
}
