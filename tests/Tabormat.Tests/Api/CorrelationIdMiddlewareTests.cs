using Microsoft.AspNetCore.Http;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Tabormat.Api.Middleware;

namespace Tabormat.Tests.Api;

/// <summary>
/// X-Correlation-Id: převezme se od klienta (frontend, proxy), jen když je to 1 až 64 znaků z [A-Za-z0-9._-]; jinak (chybí,
/// je delší, nese jiné znaky) se použije TraceIdentifier požadavku. Vrací se v odpovědi a je v každém logu zpracování
/// požadavku (Seq), takže klient do nich nezapíše nic jiného než krátký identifikátor.
/// </summary>
[TestFixture]
public class CorrelationIdMiddlewareTests
{
    private sealed class CapturingSink : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];

        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }

    private static async Task<(HttpContext Context, LogEvent Logged)> InvokeAsync(string? clientCorrelationId)
    {
        var sink = new CapturingSink();
        using var logger = new LoggerConfiguration().Enrich.FromLogContext().WriteTo.Sink(sink).CreateLogger();
        var context = new DefaultHttpContext { TraceIdentifier = "0HN7:00000001" };
        if (clientCorrelationId is not null)
        {
            context.Request.Headers["X-Correlation-Id"] = clientCorrelationId;
        }
        var middleware = new CorrelationIdMiddleware(_ =>
        {
            logger.Information("handling request");
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context);

        return (context, sink.Events.Single());
    }

    private const string ServerId = "0HN7:00000001";

    [TestCase(null, ServerId)]
    [TestCase("frontend-4f2a", "frontend-4f2a")]
    [TestCase("A.b_c-9", "A.b_c-9")]
    [TestCase("x", "x")]
    public async Task Request_CorrelationId_IsReturnedAndLogged(string? clientCorrelationId, string expected)
    {
        var (context, logged) = await InvokeAsync(clientCorrelationId);

        Assert.That(context.Response.Headers["X-Correlation-Id"].ToString(), Is.EqualTo(expected));
        Assert.That(logged.Properties["CorrelationId"].ToString(), Is.EqualTo($"\"{expected}\""));
    }

    [Test]
    public async Task Request_CorrelationIdOf64Characters_IsKept()
    {
        var longest = new string('a', 64);

        var (context, _) = await InvokeAsync(longest);

        Assert.That(context.Response.Headers["X-Correlation-Id"].ToString(), Is.EqualTo(longest));
    }

    // Anything else from the client is replaced by the id of the server: it would otherwise go as it is into the answer and into every log line of the
    // request (a megabyte, a line break that forges a log line, a header the proxy reads).
    [TestCase("")]
    [TestCase(" ")]
    [TestCase("a b")]
    [TestCase("abc\r\nX-Injected: 1")]
    [TestCase("abc\n")]
    [TestCase("0HN7:00000002")]
    [TestCase("korelace-č")]
    [TestCase("<script>")]
    [TestCase("abc/def")]
    public async Task Request_CorrelationIdWithOtherCharacters_IsReplacedByTheServerId(string clientCorrelationId)
    {
        var (context, logged) = await InvokeAsync(clientCorrelationId);

        Assert.Multiple(() =>
        {
            Assert.That(context.Response.Headers["X-Correlation-Id"].ToString(), Is.EqualTo(ServerId));
            Assert.That(logged.Properties["CorrelationId"].ToString(), Is.EqualTo($"\"{ServerId}\""));
        });
    }

    [Test]
    public async Task Request_CorrelationIdLongerThan64Characters_IsReplacedByTheServerId()
    {
        var (context, _) = await InvokeAsync(new string('a', 65));

        Assert.That(context.Response.Headers["X-Correlation-Id"].ToString(), Is.EqualTo(ServerId));
    }

    [Test]
    public async Task Request_SeveralCorrelationIdHeaders_TakeTheFirstOnlyWhenItIsValid()
    {
        var context = new DefaultHttpContext { TraceIdentifier = ServerId };
        context.Request.Headers["X-Correlation-Id"] = new Microsoft.Extensions.Primitives.StringValues(["bad value", "good-id"]);
        var middleware = new CorrelationIdMiddleware(_ => Task.CompletedTask);

        await middleware.InvokeAsync(context);

        Assert.That(context.Response.Headers["X-Correlation-Id"].ToString(), Is.EqualTo(ServerId));
    }
}
