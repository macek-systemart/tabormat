using System.Security.Claims;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Tabormat.Api.Mcp;

/// <summary>
/// What a call of the tool costs of the read budget (<c>Mcp:ReadPermitLimit</c> per minute), counting the permit every request to <c>/mcp</c> already spent. A tool
/// that is one query costs the one permit of the request and needs no mark; a tool built from many queries (<c>triage_inbox</c> reads up to twenty messages and looks up
/// the applications of each sender, <c>get_event_readiness</c> asks the services of the event and of its applications) marks its cost here, so a loop of calls cannot do a hundred times the work
/// of a hundred single reads.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class McpReadCostAttribute(int permits) : Attribute
{
    /// <summary>The permits of the read budget one call costs, at least 2 (a tool that costs 1 needs no mark).</summary>
    public int Permits { get; } = permits >= 2 ? permits : throw new ArgumentOutOfRangeException(nameof(permits), permits, "A mark is for a tool that costs more than the request.");
}

/// <summary>
/// The extra read budget of the tools that cost more than one request (<see cref="McpReadCostAttribute"/>), spent where the call is made, like the write budget
/// (<see cref="McpWriteBudget"/>): a call-tool filter of the SDK, which sees the tool it matched and the grant it runs for. A refused call does not run and spends
/// nothing; the answer is a tool result with <c>isError</c> and a text for the model.
/// </summary>
public static class McpReadCost
{
    public const string RefusedText = "Tento nástroj je náročný a rozpočet čtení tohoto spojení na minutu už nestačí, nástroj nebyl spuštěn. Počkejte chvíli a zkuste to znovu, nebo použijte jednodušší nástroj.";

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

    /// <summary>The cost a tool marks (the permits of the whole call, the one of the request included), or null for a tool that costs the one permit of its request.</summary>
    public static int? CostOf(IEnumerable<object>? toolMetadata) => toolMetadata?.OfType<McpReadCostAttribute>().FirstOrDefault()?.Permits;

    /// <summary>
    /// The result that refuses the call, or null when it may run: a tool without a mark is never limited here, a marked tool spends the permits beyond the one of the
    /// request from the budget of the grant of <paramref name="user"/>. Without a grant (or a limiter) the request would not have passed the guard, so there is nothing
    /// to count and the call goes on to the SDK, which refuses it on its own.
    /// </summary>
    public static CallToolResult? Refuse(IEnumerable<object>? toolMetadata, ClaimsPrincipal? user, McpRateLimiter? limiter)
    {
        if (CostOf(toolMetadata) is not { } cost || user is null || McpPrincipal.GrantIdOf(user) is not { } grantId || limiter is null)
        {
            return null;
        }

        return limiter.TryAcquireRead(grantId, cost - 1, out _) ? null : McpToolResult.Error(RefusedText);
    }
}
