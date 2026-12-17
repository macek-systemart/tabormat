using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Tabormat.Api.Mcp.Tools;
using Tabormat.Shared;

namespace Tabormat.Api.Mcp;

/// <summary>
/// The tools the owner of the instance turned off (<see cref="McpInstanceSnapshot.DisabledTools"/>, the page "AI asistent → Nástroje"): they are left out of the list of the tools
/// and a call of one is refused with a sentence that says why and where to turn it on, never as an unknown tool. The list is only what a client is offered: a client keeps the
/// list it read (a stateless server sends no <c>list_changed</c>), so the refusal of the call is what enforces the switch. The call filter runs after the audit and the log
/// (a refusal is audited) and before the input guard and the budgets (a refused call costs nothing). A call of a tool that writes by a grant that only reads is answered by
/// <see cref="McpGuardMiddleware"/> with the same sentence, because the SDK would refuse it for the scope before this filter runs.
/// <para>
/// A tool that has nothing to give without the access to every value (<see cref="NeedsAllData"/>) is off in the same way while the owner has not given it.
/// </para>
/// </summary>
public static class McpToolSwitches
{
    /// <summary>The refusal of a tool that is off, in the words the model passes on to the user.</summary>
    public static string DisabledText(string title) => $"Nástroj „{title}“ má pořadatel vypnutý. Zapnout ho může v aplikaci: AI asistent → Nástroje.";

    /// <summary>The refusal of a tool that needs the access to every value while the owner has not given it.</summary>
    public const string AllDataText = "Obsah souborů asistent čte jen s přístupem AI ke všem údajům. Povolit ho může pořadatel v aplikaci: AI asistent → Nástroje.";

    /// <summary>Whether <paramref name="tool"/> works only with the access to every value (<see cref="McpInstanceSnapshot.AllowSensitiveData"/>).</summary>
    public static bool NeedsAllData(string tool) => tool == FileTools.ToolName;

    private static bool IsOff(McpInstanceSnapshot snapshot, string tool) => snapshot.IsToolDisabled(tool) || NeedsAllData(tool) && !snapshot.AllowSensitiveData;

    /// <summary>The refusal of a call of <paramref name="tool"/>: its title, or its name when the server does not know it.</summary>
    public static CallToolResult Refusal(string tool) => McpToolResult.Error(DisabledText(McpToolCatalog.Find(tool)?.Attribute.Title ?? tool));

    public static McpRequestFilter<ListToolsRequestParams, ListToolsResult> ListFilter => next => async (context, cancellationToken) =>
    {
        var result = await next(context, cancellationToken);
        if (context.Services?.GetService<McpInstanceState>() is not { } state)
        {
            return result;
        }

        var snapshot = await state.GetAsync(cancellationToken);
        result.Tools = [.. result.Tools.Where(tool => !IsOff(snapshot, tool.Name))];
        return result;
    };

    public static McpRequestFilter<CallToolRequestParams, CallToolResult> CallFilter => next => async (context, cancellationToken) =>
    {
        if (context.MatchedPrimitive is not null && context.Params?.Name is { } tool && context.Services?.GetService<McpInstanceState>() is { } state
            && await state.GetAsync(cancellationToken) is var snapshot && IsOff(snapshot, tool))
        {
            McpAudit.Refused(McpAuditReasons.ToolDisabled, StatusCodes.Status403Forbidden);
            if (!McpPolicies.IsWrite(context.MatchedPrimitive.Metadata) && context.User is { } user && McpPrincipal.UserIdOf(user) is { } userId)
            {
                // The audit filter keeps only the tools that write; the refusal of a tool that reads is written here, so the owner sees that an AI tried a tool he turned off.
                await McpAudit.RecordDisabledToolAsync(context.Services!, userId, McpPrincipal.GrantIdOf(user), tool);
            }

            return snapshot.IsToolDisabled(tool) ? Refusal(tool) : McpToolResult.Error(AllDataText);
        }

        return await next(context, cancellationToken);
    };
}
