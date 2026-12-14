using System.Text.RegularExpressions;
using Serilog.Context;

namespace Tabormat.Api.Middleware;

/// <summary>
/// The correlation id of a request: the client's <c>X-Correlation-Id</c> (the frontend, a proxy) when it is 1 to 64 characters of
/// <c>[A-Za-z0-9._-]</c>, otherwise the id the server gave the request. It goes into the answer and into every log line of the request, so
/// nothing else a client sends there (a megabyte, a line break that forges a log line) gets through.
/// </summary>
public partial class CorrelationIdMiddleware
{
    private const string CorrelationIdHeader = "X-Correlation-Id";
    private readonly RequestDelegate _next;

    public CorrelationIdMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    [GeneratedRegex(@"\A[A-Za-z0-9._-]{1,64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex AcceptedId();

    public async Task InvokeAsync(HttpContext context)
    {
        var fromClient = context.Request.Headers[CorrelationIdHeader].FirstOrDefault();
        var correlationId = fromClient is not null && AcceptedId().IsMatch(fromClient) ? fromClient : context.TraceIdentifier;

        context.Response.Headers[CorrelationIdHeader] = correlationId;

        using (LogContext.PushProperty("CorrelationId", correlationId))
        {
            await _next(context);
        }
    }
}
