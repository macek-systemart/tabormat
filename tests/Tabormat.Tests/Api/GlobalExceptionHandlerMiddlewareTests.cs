using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tabormat.Api.Middleware;

namespace Tabormat.Tests.Api;

[TestFixture]
public class GlobalExceptionHandlerMiddlewareTests
{
    private static async Task<(int Status, string? Error)> InvokeAsync(Exception exception)
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        var middleware = new GlobalExceptionHandlerMiddleware(
            _ => throw exception, NullLogger<GlobalExceptionHandlerMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        context.Response.Body.Position = 0;
        using var json = await JsonDocument.ParseAsync(context.Response.Body);
        return (context.Response.StatusCode, json.RootElement.GetProperty("error").GetString());
    }

    /// <summary>Request the client aborted: the token of RequestAborted is cancelled and the endpoint throws on it.</summary>
    private static DefaultHttpContext CreateAbortedContext(CancellationTokenSource aborted)
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        context.RequestAborted = aborted.Token;
        aborted.Cancel();
        return context;
    }

    private static void VerifyLogged(Mock<ILogger<GlobalExceptionHandlerMiddleware>> logger, LogLevel level, Times times) =>
        logger.Verify(
            x => x.Log(
                level,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((v, t) => true),
                It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            times);

    [Test]
    public async Task InvokeAsync_ConcurrencyConflict_Returns409WithCzechMessage()
    {
        // Regression (domain#17): a lost concurrent update surfaces as 409, not as a silent overwrite or 500
        var (status, error) = await InvokeAsync(new DbUpdateConcurrencyException("conflict"));

        Assert.That(status, Is.EqualTo(StatusCodes.Status409Conflict));
        Assert.That(error, Does.Contain("mezitím změnil"));
    }

    [Test]
    public async Task InvokeAsync_UnexpectedException_Returns500()
    {
        var (status, error) = await InvokeAsync(new InvalidOperationException("boom"));

        Assert.That(status, Is.EqualTo(StatusCodes.Status500InternalServerError));
        Assert.That(error, Is.EqualTo("Nastala neočekávaná chyba. Zkuste to prosím znovu."));
    }

    [Test]
    public async Task InvokeAsync_RequestAbortedByClient_Returns499WithoutBodyAndWithoutErrorLog()
    {
        // Regression (domain#24): a closed browser or a proxy timeout during an export was logged as an unhandled
        // error (false alarm in Seq) and the middleware tried to write a 500 body to a client that was gone
        using var aborted = new CancellationTokenSource();
        var context = CreateAbortedContext(aborted);
        var logger = new Mock<ILogger<GlobalExceptionHandlerMiddleware>>();
        var middleware = new GlobalExceptionHandlerMiddleware(
            ctx => throw new OperationCanceledException(ctx.RequestAborted), logger.Object);

        await middleware.InvokeAsync(context);

        Assert.That(context.Response.StatusCode, Is.EqualTo(499));
        Assert.That(context.Response.Body.Length, Is.EqualTo(0));
        VerifyLogged(logger, LogLevel.Error, Times.Never());
        VerifyLogged(logger, LogLevel.Warning, Times.Never());
        VerifyLogged(logger, LogLevel.Information, Times.Once());
    }

    [Test]
    public async Task InvokeAsync_RequestAbortedAfterResponseStarted_LeavesResponseUntouched()
    {
        using var aborted = new CancellationTokenSource();
        var context = CreateAbortedContext(aborted);
        context.Features.Set<IHttpResponseFeature>(new StartedResponseFeature());
        var middleware = new GlobalExceptionHandlerMiddleware(
            ctx => throw new OperationCanceledException(ctx.RequestAborted),
            NullLogger<GlobalExceptionHandlerMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        Assert.That(context.Response.Body.Length, Is.EqualTo(0));
    }

    [Test]
    public async Task InvokeAsync_CancellationNotCausedByClient_Returns500AndLogsError()
    {
        // A timeout inside the server (e.g. a cancelled internal operation) is still a server error
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        var logger = new Mock<ILogger<GlobalExceptionHandlerMiddleware>>();
        var middleware = new GlobalExceptionHandlerMiddleware(
            _ => throw new TaskCanceledException("internal timeout"), logger.Object);

        await middleware.InvokeAsync(context);

        context.Response.Body.Position = 0;
        using var json = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status500InternalServerError));
        Assert.That(json.RootElement.GetProperty("error").GetString(), Is.EqualTo("Nastala neočekávaná chyba. Zkuste to prosím znovu."));
        VerifyLogged(logger, LogLevel.Error, Times.Once());
    }

    /// <summary>Response whose headers have already been sent; its status can no longer change.</summary>
    private sealed class StartedResponseFeature : HttpResponseFeature
    {
        public override bool HasStarted => true;
    }
}
