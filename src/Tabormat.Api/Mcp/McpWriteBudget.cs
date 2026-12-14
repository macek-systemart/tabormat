using System.Security.Claims;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Tabormat.Shared;

namespace Tabormat.Api.Mcp;

/// <summary>
/// The write budget of a grant (<c>Mcp:WritePermitLimit</c> per minute), spent where the call is made (D-108): a call-tool filter of the SDK, which runs
/// once for every <c>tools/call</c> the SDK is about to execute and knows the tool it matched and the user it runs for. Counting here, not in the middleware
/// that reads the body ahead of the SDK, means the budget cannot be dodged by a request the two parsers read differently (a body the middleware takes for
/// something else, a call it does not see): what runs is what is counted. A refused call does not run; the answer is a tool result with <c>isError</c> and a
/// text for the model, which is how MCP tells a model that a call failed and why (the HTTP 429 of the read budget is for the transport, not for a call).
/// </summary>
public static class McpWriteBudget
{
    public const string RefusedText = "Příliš mnoho zápisů za krátkou dobu, zápis nebyl proveden. Počkejte chvíli a zkuste to znovu.";

    public const string NoGrantText = "Zápis nelze provést: spojení nemá žádné oprávnění.";

    /// <summary>The filter to register with <c>WithRequestFilters</c>.</summary>
    public static McpRequestFilter<CallToolRequestParams, CallToolResult> Filter => next => async (context, cancellationToken) =>
    {
        var limiter = context.Services?.GetService<McpRateLimiter>();
        if (Refuse(context.MatchedPrimitive?.Metadata, context.User, limiter) is { } refusal)
        {
            return refusal;
        }

        return await next(context, cancellationToken);
    };

    /// <summary>
    /// The result that refuses the call, or null when it may run: a tool that is not a write tool is never limited here, a write tool costs one permit of the
    /// grant of <paramref name="user"/>, and a write tool without a grant (or without a limiter to count it) is refused: nothing is let through unaccounted.
    /// </summary>
    public static CallToolResult? Refuse(IEnumerable<object>? toolMetadata, ClaimsPrincipal? user, McpRateLimiter? limiter)
    {
        if (!McpPolicies.IsWrite(toolMetadata))
        {
            return null;
        }

        if (user is null || McpPrincipal.GrantIdOf(user) is not { } grantId || limiter is null)
        {
            McpAudit.Refused(McpAuditReasons.NoGrant, StatusCodes.Status403Forbidden);
            return McpToolResult.Error(NoGrantText);
        }

        if (limiter.TryAcquireWrite(grantId, out _))
        {
            return null;
        }

        McpAudit.Refused(McpAuditReasons.Budget);
        return McpToolResult.Error(RefusedText);
    }
}
