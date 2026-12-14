using System.Diagnostics;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Serilog.Events;

namespace Tabormat.Api.Mcp;

/// <summary>
/// The log of the tool calls (D-113): which tool, under which grant, how long it took and how it ended (<c>ok</c>, <c>error</c> for a result with
/// <c>isError</c>, <c>exception</c>), and nothing else. The arguments and the results are the data of the user (names of children, text of mail): they never
/// reach a log line, and neither does the text of an exception (the type is enough to find it). A call-tool filter of the SDK, registered first so it also sees
/// the calls the write budget refuses.
/// <para>
/// D-114: the SDK would log a failure of a tool itself, at the error level and with the exception (its message, and for an unknown tool the name the caller made up),
/// and answer with an English line. So an exception of a tool is caught here, logged by its type alone and answered with the Czech <see cref="McpToolResult.FailedText"/>;
/// only a protocol error of the SDK (an unknown tool, a refused call) goes on to be answered as a JSON-RPC error, and <see cref="IsProtocolError"/> keeps the SDK from
/// logging that with the name in it. A tool is named in the log only when the server has it, otherwise it is "unknown".
/// </para>
/// </summary>
public static class McpCallLog
{
    public const string UnknownTool = "unknown";

    /// <summary>Whether a log event carries a protocol error of the MCP SDK: its text names what the caller asked for, which is not ours to put in a log (excluded in <c>Program</c>).</summary>
    public static bool IsProtocolError(LogEvent logEvent) => logEvent.Exception is McpProtocolException;

    public static McpRequestFilter<CallToolRequestParams, CallToolResult> Filter => next => async (context, cancellationToken) =>
    {
        var logger = context.Services?.GetService<ILoggerFactory>()?.CreateLogger(typeof(McpCallLog).FullName!);
        var tool = context.MatchedPrimitive is null ? UnknownTool : context.Params?.Name ?? UnknownTool;
        var grant = context.User is { } user ? McpPrincipal.GrantIdOf(user) : null;
        var started = Stopwatch.GetTimestamp();
        var outcome = "exception";
        try
        {
            var result = await next(context, cancellationToken);
            outcome = result.IsError == true ? "error" : "ok";
            return result;
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger?.LogWarning("MCP tool {Tool} of grant {GrantId} failed with {ExceptionType} after {ElapsedMs} ms.", tool, grant, exception.GetType().Name,
                (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            if (exception is McpProtocolException)
            {
                throw;
            }

            McpAudit.Status(StatusCodes.Status500InternalServerError);
            return McpToolResult.Error(McpToolResult.FailedText);
        }
        finally
        {
            if (outcome != "exception")
            {
                logger?.LogInformation("MCP tool {Tool} of grant {GrantId} finished {Outcome} in {ElapsedMs} ms.", tool, grant, outcome,
                    (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }
        }
    };
}
