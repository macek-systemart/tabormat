using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.ServiceDefaults;

namespace Tabormat.Api.Middleware;

public class GlobalExceptionHandlerMiddleware
{
    /// <summary>Nestandardní „Client Closed Request“ (nginx) — klient spojení zavřel dřív, než dostal odpověď.</summary>
    private const int StatusCodeClientClosedRequest = 499;

    private readonly RequestDelegate _next;
    private readonly ILogger<GlobalExceptionHandlerMiddleware> _logger;

    public GlobalExceptionHandlerMiddleware(RequestDelegate next, ILogger<GlobalExceptionHandlerMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            // Souběžná změna téhož záznamu (např. pořadatel schvaluje, zatímco rodič ruší) — vyhrál první zápis.
            _logger.LogWarning(ex, "Souběžná změna záznamu při zpracování {Method} {Path}",
                context.Request.Method, RequestPathRedaction.Redact(context.Request.Path.Value));

            await WriteErrorAsync(context, HttpStatusCode.Conflict,
                "Záznam mezitím změnil někdo jiný. Načtěte stránku znovu a akci zopakujte.");
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // Klient požadavek přerušil (zavřený prohlížeč, timeout proxy) — není to chyba serveru a odpověď už nikdo
            // nečte. Tělo se nepíše; 499 (Client Closed Request) jen do logu požadavku, pokud odpověď ještě nezačala.
            _logger.LogInformation("Klient přerušil požadavek {Method} {Path}",
                context.Request.Method, RequestPathRedaction.Redact(context.Request.Path.Value));

            if (!context.Response.HasStarted)
            {
                context.Response.StatusCode = StatusCodeClientClosedRequest;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Neošetřená výjimka při zpracování {Method} {Path}",
                context.Request.Method, RequestPathRedaction.Redact(context.Request.Path.Value));

            // The frontend shows this message as it is: the same words as its own unexpected error (D-070).
            await WriteErrorAsync(context, HttpStatusCode.InternalServerError,
                "Nastala neočekávaná chyba. Zkuste to prosím znovu.");
        }
    }

    private static async Task WriteErrorAsync(HttpContext context, HttpStatusCode statusCode, string error)
    {
        context.Response.StatusCode = (int)statusCode;
        context.Response.ContentType = "application/json";

        var traceId = Activity.Current?.Id ?? context.TraceIdentifier;
        var response = JsonSerializer.Serialize(new
        {
            error,
            traceId
        });

        await context.Response.WriteAsync(response);
    }
}
