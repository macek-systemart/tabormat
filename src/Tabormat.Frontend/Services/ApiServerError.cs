using System.Text.Json;
using Tabormat.Frontend.ApiClient;

namespace Tabormat.Frontend.Services;

/// <summary>
/// The Czech message the API sent with an error response. Controllers answer service errors as <c>{ "error": "…" }</c>
/// (some as ProblemDetails with <c>detail</c>). For a status code declared in the OpenAPI contract the NSwag client
/// deserializes the body into <see cref="ProblemDetails"/> – the "error" member lands in
/// <see cref="ProblemDetails.Extensions"/> and <see cref="ApiException.Response"/> stays empty; for any other status
/// code the raw body is in <see cref="ApiException.Response"/>. Reading only <c>Result.Detail</c> misses both.
/// </summary>
public static class ApiServerError
{
    /// <summary>
    /// A 429 of a password check (password change, account deletion) without a message: the per-user limiter of 5 checks
    /// per 15 minutes answers without a body (D-043). Says when to try again, like the server's lockout message.
    /// </summary>
    public const string PasswordCheckLimited = "Příliš mnoho pokusů o ověření hesla. Zkuste to znovu za 15 minut.";

    /// <summary>
    /// A 429 of the sign-in endpoints (login, registration, the e-mail code): the per-network limiter of 10 requests per
    /// minute answers without a body.
    /// </summary>
    public const string AuthRateLimited = "Příliš mnoho pokusů. Zkuste to prosím za minutu.";

    /// <summary>The server's message, or null when the response carries none (network error, validation problem …).</summary>
    public static string? TryGetMessage(Exception exception) => exception switch
    {
        ApiException<ProblemDetails> { Result: { } problem } problemEx => FromProblemDetails(problem) ?? FromResponseBody(problemEx.Response),
        ApiException apiEx => FromResponseBody(apiEx.Response),
        FileDownloadException downloadEx => FromResponseBody(downloadEx.ResponseBody),
        _ => null
    };

    /// <summary>The server's message, otherwise the caller's Czech fallback for the action.</summary>
    public static string MessageOr(Exception exception, string fallback) => TryGetMessage(exception) ?? fallback;

    /// <summary>What a failed connection says, in <see cref="Describe"/> and everywhere else in the frontend (D-070).</summary>
    public const string ConnectionFailed = "Nepodařilo se připojit k serveru.";

    /// <summary>
    /// What a failure that is neither the server's answer nor the network says, in <see cref="Describe"/> and everywhere
    /// else in the frontend (D-070: one text instead of „Neočekávaná chyba.“, „… při nahrávání dokumentu.“ and others).
    /// </summary>
    public const string Unexpected = "Nastala neočekávaná chyba. Zkuste to prosím znovu.";

    /// <summary>
    /// The message of a failed request for the user (audit A21: one pattern instead of four copied catch blocks per
    /// call). A ProblemDetails answer gives the server's message (otherwise <paramref name="fallback"/>), any other API
    /// answer the caller's <paramref name="fallback"/> for the action, a failed connection <see cref="ConnectionFailed"/>
    /// with <c>IsNetworkError</c> (<c>ErrorState</c> then says to check the connection) and anything else
    /// <see cref="Unexpected"/> (one text each, D-070: callers no longer word them their own way). A page or tab load shows
    /// it in <c>ErrorState</c>, an action in its dialog or a toast; <see cref="IApiErrorHandler"/> stays for actions that
    /// have no text of their own (status-code messages).
    /// </summary>
    public static (string Message, bool IsNetworkError) Describe(Exception exception, string fallback) =>
        exception switch
        {
            ApiException<ProblemDetails> problem => (MessageOr(problem, fallback), false),
            ApiException => (fallback, false),
            HttpRequestException => (ConnectionFailed, true),
            _ => (Unexpected, false)
        };

    /// <summary>The message of a deserialized error answer: its detail, or the "error" of a service.</summary>
    public static string? FromProblemDetails(ProblemDetails problem)
    {
        if (!string.IsNullOrWhiteSpace(problem.Detail))
            return problem.Detail;

        if (problem.Extensions is null)
            return null;

        foreach (var key in new[] { "error", "Error" })
        {
            if (problem.Extensions.TryGetValue(key, out var value) && AsText(value) is { } text)
                return text;
        }

        return null;
    }

    /// <summary>The message of a raw error body (<c>{ "error": "…" }</c> or ProblemDetails), e.g. of a response read with a plain HttpClient.</summary>
    public static string? FromResponseBody(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return null;

        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return null;

            foreach (var key in new[] { "detail", "error", "Error" })
            {
                if (document.RootElement.TryGetProperty(key, out var value) && AsText(value) is { } text)
                    return text;
            }
        }
        catch (JsonException)
        {
            // Not a JSON body (proxy error page …).
        }

        return null;
    }

    /// <summary>
    /// The message of a failed action for the user: the service error (<see cref="TryGetMessage"/>) or, for a failed model
    /// validation, the messages of the invalid fields (ProblemDetails <c>errors</c>, each once, joined by a space), so the
    /// user sees what to fix. Reads both shapes the client throws: <see cref="ProblemDetails"/> of a status code declared
    /// in the contract, the raw body of any other. Null when the response carries none.
    /// </summary>
    public static string? TryGetMessageWithValidation(Exception exception) =>
        TryGetMessage(exception) ?? exception switch
        {
            ApiException<ProblemDetails> { Result: { } problem } => JoinMessages(
                ApiErrorHandler.GetValidationErrors(problem).Values.SelectMany(messages => messages)),
            ApiException apiEx => FromValidationErrors(apiEx.Response),
            _ => null
        };

    /// <summary><see cref="TryGetMessageWithValidation"/>, otherwise the caller's Czech fallback for the action.</summary>
    public static string MessageWithValidationOr(Exception exception, string fallback) =>
        TryGetMessageWithValidation(exception) ?? fallback;

    private static string? JoinMessages(IEnumerable<string> messages)
    {
        var distinct = messages.Where(message => !string.IsNullOrWhiteSpace(message)).Distinct().ToList();
        return distinct.Count == 0 ? null : string.Join(" ", distinct);
    }

    private static string? FromValidationErrors(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return null;

        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("errors", out var errors)
                || errors.ValueKind != JsonValueKind.Object)
                return null;

            var messages = errors.EnumerateObject()
                .Where(field => field.Value.ValueKind == JsonValueKind.Array)
                .SelectMany(field => field.Value.EnumerateArray())
                .Select(message => AsText(message))
                .OfType<string>()
                .Distinct()
                .ToList();
            return messages.Count == 0 ? null : string.Join(" ", messages);
        }
        catch (JsonException)
        {
            return null; // not a JSON body: no message, the caller uses its own text
        }
    }

    private static string? AsText(object? value)
    {
        var text = value switch
        {
            JsonElement { ValueKind: JsonValueKind.String } element => element.GetString(),
            string s => s,
            _ => null
        };
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }
}
