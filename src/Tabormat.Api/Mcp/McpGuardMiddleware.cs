using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Tabormat.Application.Security;

namespace Tabormat.Api.Mcp;

/// <summary>
/// What is checked on an authenticated request to <c>/mcp</c> before the SDK sees it (D-108), where the grant of the caller is known and the tool is
/// named in the body (a <c>tools/call</c> of JSON-RPC): the read budget of the grant (<see cref="McpRateLimiter"/>) and the scope the tool needs. A tool that
/// writes is one whose policy is <see cref="McpPolicies.Write"/>; a call of it by a grant that holds only the read scope is answered by a real HTTP <c>403</c>
/// with <c>WWW-Authenticate: Bearer error="insufficient_scope"</c> (RFC 6750), which a client understands as "ask the user for more" — a JSON-RPC error inside
/// a <c>200</c> would not tell it. The body is read only up to one MiB (a request is a few hundred bytes) and is given back to the SDK untouched; the arguments
/// of the call are never copied or logged here.
/// <para>
/// This middleware is a convenience and a first line, not the enforcement: the SDK enforces the policy of every tool per call (<c>[Authorize]</c>) and the
/// <b>write budget is spent in the call-tool filter of the SDK</b> (<see cref="McpWriteBudget"/>), which sees exactly the call that runs. Whatever this
/// parser reads differently from the SDK's can therefore cost a client the nicer answer, never the budget or the scope. To keep the two from drifting
/// apart the guard also refuses what it cannot read as one JSON-RPC message: a body that is not JSON, or JSON that is not an object (a batch, which MCP no
/// longer has and the SDK does not run), is a <c>400</c> here instead of a request passed on to be read by another parser.
/// </para>
/// <para>
/// A tool that writes and that the owner of the instance turned off (<see cref="McpToolSwitches"/>) is not refused for the scope: asking the user for more access would not
/// help. The SDK would refuse the scope before the filter of the switches runs, so the guard answers that call itself, with the result of the filter (<c>isError</c> and the
/// sentence that the tool is off, inside a <c>200</c> of JSON-RPC) and its audit entry.
/// </para>
/// </summary>
public sealed class McpGuardMiddleware(RequestDelegate next, IOptions<McpServerOptions> serverOptions, McpRateLimiter limiter, McpInstanceState state)
{
    public const int MaxBodyBytes = 1 << 20;

    public const string TooManyRequestsError = "Aplikace posílá příliš mnoho požadavků. Zkuste to znovu za chvíli.";
    public const string PayloadTooLargeError = "Požadavek je příliš velký.";

    public const int JsonRpcParseError = -32700;
    public const int JsonRpcInvalidRequest = -32600;

    private enum Peek
    {
        Ok,
        TooLarge,
        NotJson,
        NotOneMessage,
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (!context.Request.Path.StartsWithSegments(McpEndpoints.Path) || context.User.Identity?.IsAuthenticated != true
            || McpPrincipal.GrantIdOf(context.User) is not { } grantId)
        {
            await next(context);
            return;
        }

        // Every request costs a permit before its body is looked at, so a body that is refused below (too big, not JSON, not one message) is paid for as well:
        // a grant cannot make the server parse a megabyte of garbage as often as it likes.
        if (!limiter.TryAcquireRequest(grantId, out var retryAfter))
        {
            await RefuseTooManyAsync(context, retryAfter);
            return;
        }

        string? toolName = null;
        JsonNode? requestId = null;
        if (HttpMethods.IsPost(context.Request.Method))
        {
            switch (await TryPeekToolCallAsync(context, (name, id) => (toolName, requestId) = (name, id)))
            {
                case Peek.TooLarge:
                    context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                    await context.Response.WriteAsJsonAsync(new { error = PayloadTooLargeError }, context.RequestAborted);
                    return;
                case Peek.NotJson:
                    await RefuseBodyAsync(context, JsonRpcParseError, "Parse error: the body is not JSON.");
                    return;
                case Peek.NotOneMessage:
                    await RefuseBodyAsync(context, JsonRpcInvalidRequest, "Invalid request: the body must be one JSON-RPC message.");
                    return;
            }
        }

        if (toolName is not null && IsWriteTool(toolName) && !McpPrincipal.HasScope(context.User, McpScopes.Write))
        {
            if ((await state.GetAsync(context.RequestAborted)).IsToolDisabled(toolName))
            {
                await AnswerDisabledAsync(context, grantId, toolName, requestId);
                return;
            }

            context.Items[McpAuth.RequiredScopeItem] = McpScopes.Write;
            if (McpPrincipal.UserIdOf(context.User) is { } userId)
            {
                await McpAudit.RecordScopeRefusalAsync(context.RequestServices, userId, grantId, toolName);
            }

            await context.ForbidAsync(McpAuth.Scheme);
            return;
        }

        // The SDK refuses a call whose role policy does not hold before any filter of ours runs, so the audit cannot see that refusal there: it is noted here, where the tool
        // and the user are known. The SDK still decides (this only evaluates the same policies once more and writes the entry); a call it refuses is answered by it.
        if (toolName is not null && McpPrincipal.UserIdOf(context.User) is { } roleUserId && ToolMetadata(toolName) is { } metadata && McpPolicies.IsWrite(metadata)
            && !await RolePoliciesHoldAsync(context, metadata))
        {
            await McpAudit.RecordRoleRefusalAsync(context.RequestServices, roleUserId, grantId, toolName);
        }

        await next(context);
    }

    private IEnumerable<object>? ToolMetadata(string name) =>
        serverOptions.Value.ToolCollection is { } tools && tools.TryGetPrimitive(name, out var tool) ? tool.Metadata : null;

    private bool IsWriteTool(string name) => McpPolicies.IsWrite(ToolMetadata(name));

    private static async Task<bool> RolePoliciesHoldAsync(HttpContext context, IEnumerable<object> metadata)
    {
        var authorization = context.RequestServices.GetRequiredService<IAuthorizationService>();
        foreach (var data in metadata.OfType<IAuthorizeData>().Where(d => d.Policy is { } policy && McpPolicies.RolePolicies.Contains(policy)))
        {
            if (!(await authorization.AuthorizeAsync(context.User, data.Policy!)).Succeeded)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The answer of the filter of the switches to a call of a tool that is off (<see cref="McpToolSwitches.Refusal"/>), for a call the SDK would refuse for the scope first.</summary>
    private static async Task AnswerDisabledAsync(HttpContext context, Guid grantId, string toolName, JsonNode? requestId)
    {
        if (McpPrincipal.UserIdOf(context.User) is { } userId)
        {
            await McpAudit.RecordDisabledToolAsync(context.RequestServices, userId, grantId, toolName);
        }

        context.RequestServices.GetService<ILoggerFactory>()?.CreateLogger(typeof(McpGuardMiddleware).FullName!)
            .LogInformation("MCP tool {Tool} of grant {GrantId} is turned off on this instance.", toolName, grantId);
        var answer = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = requestId,
            ["result"] = JsonSerializer.SerializeToNode(McpToolSwitches.Refusal(toolName), McpJsonUtilities.DefaultOptions),
        };
        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsync(answer.ToJsonString(), context.RequestAborted);
    }

    private static async Task RefuseTooManyAsync(HttpContext context, TimeSpan? retryAfter)
    {
        context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        if (retryAfter is { } after)
        {
            context.Response.Headers.RetryAfter = Math.Ceiling(after.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        }

        await context.Response.WriteAsJsonAsync(new { error = TooManyRequestsError }, context.RequestAborted);
    }

    /// <summary>The refusal of a body in the shape the SDK answers its own parse errors in (a JSON-RPC error, HTTP 400), so a client reads both the same way.</summary>
    private static async Task RefuseBodyAsync(HttpContext context, int code, string message)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsJsonAsync(new { jsonrpc = "2.0", id = (object?)null, error = new { code, message } }, context.RequestAborted);
    }

    /// <summary>
    /// Reads the body as one JSON-RPC message and, when it is a <c>tools/call</c>, hands the name of the tool and the id of the request to <paramref name="found"/>; the SDK is given
    /// the same bytes from the start. Anything that is not one message (too big, not JSON, an array or a scalar) is reported and never passed on. The limit
    /// is counted here while the bytes are read (<see cref="BoundedBody"/>), not left to the stream of the host: a seekable body, or a server that enforces
    /// no limit of its own, would otherwise let a chunked body of any size through.
    /// </summary>
    private static async Task<Peek> TryPeekToolCallAsync(HttpContext context, Action<string, JsonNode?> found)
    {
        var request = context.Request;
        if (request.ContentLength > MaxBodyBytes)
        {
            return Peek.TooLarge;
        }

        byte[]? body;
        try
        {
            body = await BoundedBody.ReadAsync(request.Body, MaxBodyBytes, context.RequestAborted);
        }
        catch (BadHttpRequestException)
        {
            // The limit of the server itself (Kestrel's MaxRequestBodySize), which may be reached first.
            return Peek.TooLarge;
        }

        if (body is null)
        {
            return Peek.TooLarge;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var message = document.RootElement;
            if (message.ValueKind != JsonValueKind.Object)
            {
                return Peek.NotOneMessage;
            }

            if (message.TryGetProperty("method", out var method) && method.ValueKind == JsonValueKind.String && method.GetString() == "tools/call"
                && message.TryGetProperty("params", out var parameters) && parameters.ValueKind == JsonValueKind.Object
                && parameters.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String && name.GetString() is { } toolName)
            {
                found(toolName, message.TryGetProperty("id", out var id) && id.ValueKind is JsonValueKind.String or JsonValueKind.Number ? JsonNode.Parse(id.GetRawText()) : null);
            }
        }
        catch (JsonException)
        {
            return Peek.NotJson;
        }

        request.Body = new MemoryStream(body, writable: false);
        return Peek.Ok;
    }
}
