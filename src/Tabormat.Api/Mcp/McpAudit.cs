using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.Enums;
using Tabormat.Shared;

namespace Tabormat.Api.Mcp;

/// <summary>
/// What a call of a tool that writes tells the audit while it runs (D-120): the thing it was about, how many things it changed, that it only previewed, that a budget
/// refused it. The audit filter (<see cref="McpAudit.Filter"/>) opens the scope of the call before the tool runs and writes the entry after it, so the tools say what they
/// know in one line each and nothing about the arguments. The scope flows with the call (<see cref="AsyncLocal{T}"/>) and does not exist outside a call of a tool that
/// writes, where every method of <see cref="McpAudit"/> does nothing.
/// </summary>
public sealed class McpAuditScope
{
    private static readonly AsyncLocal<McpAuditScope?> Holder = new();

    public static McpAuditScope? Current => Holder.Value;

    internal static void Open(McpAuditScope scope) => Holder.Value = scope;

    internal static void Close() => Holder.Value = null;

    public string? TargetType { get; set; }

    public Guid? TargetId { get; set; }

    /// <summary>How many things the call changed; null when the tool did not say (a successful call then counts as one).</summary>
    public int? Affected { get; set; }

    public bool DryRun { get; set; }

    /// <summary>The status of the answer of the service (or of a refusal): set by <see cref="McpToolResult"/> for a failed call.</summary>
    public int? StatusCode { get; set; }

    /// <summary>Why the call was refused before it ran (<c>budget</c>, <c>email_budget</c>, <c>bulk_cap</c>); null when it was not.</summary>
    public string? RejectedReason { get; set; }

    /// <summary>What a call that succeeded was instead of the plain thing it was asked (<c>draft</c>); null for the plain thing.</summary>
    public string? OkReason { get; set; }

    /// <summary>Gives back the preview token the call took (S6). Called only by <see cref="McpAudit.ReleaseClaimedPreview"/>, from a place that refuses the call before it did anything; never by the audit filter.</summary>
    public Action? ReleasePreview { get; set; }
}

/// <summary>
/// The audit of the tools that write (D-108, D-120): the notes a tool makes (<see cref="Target"/>, <see cref="Affected"/>, <see cref="DryRun"/>) and the call-tool filter that
/// writes one <see cref="Tabormat.Domain.Entities.McpAuditEntry"/> per call: the one that ran and succeeded, the one that failed and the one that was refused (a budget, the
/// cap of a bulk action). The filter is the outermost of the server's own, so nothing a later filter of ours refuses escapes it; what the SDK refuses before any filter (the role
/// of the tool) and what the scope guard refuses before the SDK are written by the guard (<see cref="RecordRoleRefusalAsync"/>, <see cref="RecordScopeRefusalAsync"/>). A tool that only reads is not audited.
/// The entry holds no argument and no value of the data, and a failure to write it never changes the answer of the call, which has already happened: it is logged
/// (the type of the exception only) and the call is answered as it was.
/// </summary>
public static class McpAudit
{
    /// <summary>The thing the call is about: its type (<c>Camp</c>, <c>Application</c>, <c>Invoice</c>, <c>InboxMessage</c>, …) and id.</summary>
    public static void Target(string type, Guid? id)
    {
        if (McpAuditScope.Current is { } scope)
        {
            scope.TargetType = type;
            scope.TargetId = id;
        }
    }

    /// <summary>How many things the call changed (a bulk action, the messages deleted). A successful call that does not say counts as one.</summary>
    public static void Affected(int count)
    {
        if (McpAuditScope.Current is { } scope)
        {
            scope.Affected = count;
        }
    }

    /// <summary>The call only previewed what it would do and changed nothing.</summary>
    public static void DryRun()
    {
        if (McpAuditScope.Current is { } scope)
        {
            scope.DryRun = true;
            scope.Affected = 0;
        }
    }

    /// <summary>
    /// The call succeeded, but as something else than the plain thing (<see cref="McpAuditReasons.Draft"/>): the entry says so, so that
    /// the list of the latest actions can tell a reply that waits for the organizer from an ordinary change (A7).
    /// </summary>
    public static void Note(string reason)
    {
        if (McpAuditScope.Current is { } scope)
        {
            scope.OkReason = reason;
        }
    }

    /// <summary>
    /// The call took the token of its preview (<see cref="McpPreviewToken.Claim"/>): <paramref name="release"/> is what gives it back, and only <see cref="ReleaseClaimedPreview"/> calls it.
    /// The audit filter does not: an error result is no proof that nothing ran (the exception of a tool is turned into one by <see cref="McpCallLog"/>, and so is an error answer of a service
    /// that had queued part of the e-mails), so a call that fails while it runs keeps the token used, and its replay is refused instead of sending again.
    /// </summary>
    public static void ClaimedPreview(Action release)
    {
        if (McpAuditScope.Current is { } scope)
        {
            scope.ReleasePreview = release;
        }
    }

    /// <summary>
    /// Gives back the preview token the call took, for a call that was refused before it did anything (the budget of e-mails, <see cref="McpWriteGuard.SpendEmails"/>); the organizer may
    /// repeat that call with the same preview. Nothing else gives a token back (S6): a call that has begun to run, and fails, has used it. Does nothing when the call took no token.
    /// </summary>
    public static void ReleaseClaimedPreview()
    {
        if (McpAuditScope.Current is { } scope)
        {
            scope.ReleasePreview?.Invoke();
            scope.ReleasePreview = null;
        }
    }

    /// <summary>The status of a failed answer, remembered for the entry (called by <see cref="McpToolResult"/>).</summary>
    public static void Status(int statusCode)
    {
        if (McpAuditScope.Current is { } scope)
        {
            scope.StatusCode = statusCode;
        }
    }

    /// <summary>The call was refused before it ran, for <paramref name="reason"/> (a budget, the cap of a bulk action).</summary>
    public static void Refused(string reason, int statusCode = StatusCodes.Status429TooManyRequests)
    {
        if (McpAuditScope.Current is { } scope)
        {
            scope.RejectedReason = reason;
            scope.StatusCode = statusCode;
        }
    }

    /// <summary>The filter to register with <c>WithRequestFilters</c>, before every other one.</summary>
    public static McpRequestFilter<CallToolRequestParams, CallToolResult> Filter => next => async (context, cancellationToken) =>
    {
        if (!McpPolicies.IsWrite(context.MatchedPrimitive?.Metadata) || context.User is not { } user || McpPrincipal.UserIdOf(user) is not { } userId)
        {
            return await next(context, cancellationToken);
        }

        var scope = new McpAuditScope();
        McpAuditScope.Open(scope);
        CallToolResult? result = null;
        try
        {
            result = await next(context, cancellationToken);
            return result;
        }
        finally
        {
            McpAuditScope.Close();
            await WriteAsync(context, userId, McpPrincipal.GrantIdOf(user), scope, result);
        }
    };

    /// <summary>
    /// A call refused by the scope guard before the SDK saw it (a read grant calling a tool that writes). The guard knows the tool and the user; the entry is written there
    /// because the call never reaches the filters.
    /// </summary>
    public static Task RecordScopeRefusalAsync(IServiceProvider services, Guid userId, Guid? grantId, string tool) => RecordRefusalAsync(services, userId, grantId, tool, McpAuditReasons.Scope);

    /// <summary>A call the role policy of the tool refuses: the SDK answers it before the filters, so the guard (which knows the tool and the user) writes the entry.</summary>
    public static Task RecordRoleRefusalAsync(IServiceProvider services, Guid userId, Guid? grantId, string tool) => RecordRefusalAsync(services, userId, grantId, tool, McpAuditReasons.Role);

    /// <summary>
    /// A call of a tool the owner of the instance turned off: written here for a tool that reads (the audit filter keeps only the tools that write) and by the guard for a call that
    /// never reaches the filters, so the user sees in the latest actions that an AI tried a tool that is off.
    /// </summary>
    public static Task RecordDisabledToolAsync(IServiceProvider services, Guid userId, Guid? grantId, string tool) =>
        RecordRefusalAsync(services, userId, grantId, tool, McpAuditReasons.ToolDisabled);

    private static async Task RecordRefusalAsync(IServiceProvider services, Guid userId, Guid? grantId, string tool, string reason)
    {
        try
        {
            await using var asyncScope = services.GetRequiredService<IServiceScopeFactory>().CreateAsyncScope();
            await asyncScope.ServiceProvider.GetRequiredService<IMcpAuditService>().RecordAsync(
                new McpAuditRecord(userId, grantId, tool, null, null, McpAuditOutcome.Rejected, StatusCodes.Status403Forbidden, reason, 0), CancellationToken.None);
        }
        catch (Exception exception)
        {
            services.GetService<ILoggerFactory>()?.CreateLogger(typeof(McpAudit).FullName!)
                .LogWarning("The audit of a refused MCP call of grant {GrantId} could not be written ({ExceptionType}).", grantId, exception.GetType().Name);
        }
    }

    private static async Task WriteAsync(RequestContext<CallToolRequestParams> context, Guid userId, Guid? grantId, McpAuditScope scope, CallToolResult? result)
    {
        if (context.Services is not { } services)
        {
            return;
        }

        var tool = context.Params?.Name ?? McpCallLog.UnknownTool;
        McpAuditRecord record;
        if (scope.RejectedReason is { } reason)
        {
            record = new McpAuditRecord(userId, grantId, tool, scope.TargetType, scope.TargetId, McpAuditOutcome.Rejected, scope.StatusCode, reason, 0);
        }
        else if (result is null || result.IsError == true)
        {
            record = new McpAuditRecord(userId, grantId, tool, scope.TargetType, scope.TargetId, McpAuditOutcome.Error, scope.StatusCode, null, 0);
        }
        else
        {
            record = new McpAuditRecord(userId, grantId, tool, scope.TargetType, scope.TargetId, McpAuditOutcome.Ok, StatusCodes.Status200OK,
                scope.DryRun ? McpAuditReasons.DryRun : scope.OkReason, scope.DryRun ? 0 : scope.Affected ?? 1);
        }

        try
        {
            // A scope of its own: the DbContext of the call may hold what a failed tool left in it, which a save of the entry must not retry.
            await using var asyncScope = services.GetRequiredService<IServiceScopeFactory>().CreateAsyncScope();
            await asyncScope.ServiceProvider.GetRequiredService<IMcpAuditService>().RecordAsync(record, CancellationToken.None);
        }
        catch (Exception exception)
        {
            services.GetService<ILoggerFactory>()?.CreateLogger(typeof(McpAudit).FullName!)
                .LogWarning("The audit of MCP tool {Tool} of grant {GrantId} could not be written ({ExceptionType}).", tool, grantId, exception.GetType().Name);
        }
    }
}
