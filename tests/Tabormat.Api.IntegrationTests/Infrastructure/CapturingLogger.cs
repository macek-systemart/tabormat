using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Tabormat.Api.IntegrationTests.Infrastructure;

/// <summary>
/// Keeps what a service logs (level and formatted message), so that a test can see what an operator would read. It replaces
/// the <c>ILogger&lt;T&gt;</c> of the service: the API logs through Serilog, which does not hand its events to other
/// <c>ILoggerProvider</c>s.
/// </summary>
public sealed class CapturingLogger<T> : ILogger<T>
{
    private readonly ConcurrentQueue<CapturedLog> _logs = new();

    public IReadOnlyList<CapturedLog> Logs => _logs.ToArray();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        _logs.Enqueue(new CapturedLog(logLevel, formatter(state, exception)));
}

public sealed record CapturedLog(LogLevel Level, string Message);
