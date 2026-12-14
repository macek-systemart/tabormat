using Microsoft.AspNetCore.Http;
using Serilog.Events;
using Tabormat.Api.Middleware;

namespace Tabormat.Tests.Api;

[TestFixture]
public class RequestLogLevelTests
{
    private static DefaultHttpContext CreateContext(int statusCode = StatusCodes.Status200OK, string path = "/api/camps")
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Response.StatusCode = statusCode;
        return context;
    }

    [Test]
    public void Get_CancellationOfRequestAbortedByClient_IsDebug()
    {
        // Regression (domain#24): the request log runs inside GlobalExceptionHandlerMiddleware and logged every request
        // the client aborted (closed browser, proxy timeout during an export) as an Error "responded 500" in Seq
        using var aborted = new CancellationTokenSource();
        var context = CreateContext();
        context.RequestAborted = aborted.Token;
        aborted.Cancel();

        var level = RequestLogLevel.Get(context, 12, new OperationCanceledException(aborted.Token));

        Assert.That(level, Is.EqualTo(LogEventLevel.Debug));
    }

    [Test]
    public void Get_CancellationNotCausedByClient_IsError()
    {
        var level = RequestLogLevel.Get(CreateContext(), 12, new TaskCanceledException("internal timeout"));

        Assert.That(level, Is.EqualTo(LogEventLevel.Error));
    }

    [Test]
    public void Get_OtherExceptionOfAbortedRequest_IsError()
    {
        using var aborted = new CancellationTokenSource();
        var context = CreateContext();
        context.RequestAborted = aborted.Token;
        aborted.Cancel();

        var level = RequestLogLevel.Get(context, 12, new InvalidOperationException("boom"));

        Assert.That(level, Is.EqualTo(LogEventLevel.Error));
    }

    [TestCase(StatusCodes.Status500InternalServerError, "/api/camps", LogEventLevel.Error)]
    [TestCase(StatusCodes.Status404NotFound, "/api/camps", LogEventLevel.Warning)]
    [TestCase(StatusCodes.Status200OK, "/health", LogEventLevel.Verbose)]
    [TestCase(StatusCodes.Status200OK, "/api/camps", LogEventLevel.Information)]
    public void Get_CompletedRequest_DependsOnStatusAndPath(int statusCode, string path, LogEventLevel expected)
    {
        var level = RequestLogLevel.Get(CreateContext(statusCode, path), 12, null);

        Assert.That(level, Is.EqualTo(expected));
    }
}
