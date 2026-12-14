using Serilog.Events;

namespace Tabormat.Api.Middleware;

/// <summary>Úroveň záznamu Serilog request logu podle výsledku požadavku.</summary>
public static class RequestLogLevel
{
    public static LogEventLevel Get(HttpContext httpContext, double elapsedMilliseconds, Exception? ex)
    {
        // Požadavek přerušený klientem není chyba serveru; Serilog k němu hlásí natvrdo 500. Informaci zapíše
        // GlobalExceptionHandlerMiddleware, request log ji pod výchozí úrovní Information nezdvojuje.
        if (ex is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
            return LogEventLevel.Debug;

        if (ex != null || httpContext.Response.StatusCode >= 500)
            return LogEventLevel.Error;

        if (httpContext.Response.StatusCode >= 400)
            return LogEventLevel.Warning;

        // Exclude health check endpoints from logging
        var path = httpContext.Request.Path.Value;
        if (path == "/health" || path == "/alive")
            return LogEventLevel.Verbose;

        return LogEventLevel.Information;
    }
}
