using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Tabormat.Api.Mcp;

/// <summary>
/// What the running call of a tool may return: everything the services give the user, or the same without the sensitive values. The owner of the instance decides
/// (<see cref="McpInstanceSnapshot.AllowSensitiveData"/>, "Povolit AI přístup ke všem údajům"), for every connected application alike. <see cref="Filter"/> reads the choice once per
/// call and keeps it for the whole call (<see cref="AsyncLocal{T}"/>), so one answer is never half of each; outside a call the sensitive values stay out. It decides only <b>what</b>
/// of an item is returned: whose items the user reads is decided by the services, the same in both states.
/// </summary>
public static class McpDataAccess
{
    private static readonly AsyncLocal<bool> Holder = new();

    /// <summary>Whether the running call returns the sensitive values too.</summary>
    public static bool AllowsSensitive => Holder.Value;

    /// <summary>The filter to register with <c>WithRequestFilters</c>, before the ones that build an answer.</summary>
    public static McpRequestFilter<CallToolRequestParams, CallToolResult> Filter => next => async (context, cancellationToken) =>
    {
        // Set inside this async method, so it flows down into the tool and never back up to the caller.
        Holder.Value = context.Services?.GetService<McpInstanceState>() is { } state && (await state.GetAsync(cancellationToken)).AllowSensitiveData;
        return await next(context, cancellationToken);
    };

    /// <summary>Opens the state for a test that builds a result without a server.</summary>
    internal static IDisposable Open(bool allowsSensitive)
    {
        var before = Holder.Value;
        Holder.Value = allowsSensitive;
        return new Restore(before);
    }

    private sealed class Restore(bool before) : IDisposable
    {
        public void Dispose() => Holder.Value = before;
    }
}

/// <summary>
/// Marks a property of an output type that holds a sensitive value (the birth number, the insurer, the health restrictions, a note or a reason of the parent, an address, the content of a
/// file). <see cref="McpToolResult.Ok{T}"/> writes it only while the owner of the instance gave the AI applications access to every value (<see cref="McpDataAccess"/>); otherwise the
/// property is not in the answer at all, so a tool may fill it without asking. The output schema has it in both states, nullable and never required. The test of the output types
/// holds every property with a sensitive name to this mark.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class McpSensitiveAttribute : Attribute;
