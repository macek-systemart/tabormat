using System.Text.Json;
using Tabormat.Frontend.ApiClient;

namespace Tabormat.Frontend.Services;

public class ApiErrorHandler : IApiErrorHandler
{
    private readonly INotificationService _notificationService;

    private static readonly Dictionary<int, string> StatusCodeMessages = new()
    {
        [400] = "Neplatný vstup.",
        [401] = "Nejste přihlášeni. Přihlaste se prosím znovu.",
        [403] = "K této akci nemáte oprávnění.",
        [404] = "Požadovaný záznam nebyl nalezen.",
        [409] = "Konflikt – záznam byl mezitím změněn.",
        [422] = "Neplatná data. Zkontrolujte formulář.",
        [429] = "Příliš mnoho požadavků. Zkuste to později.",
        [500] = "Chyba serveru. Zkuste to prosím znovu.",
        [502] = "Server je dočasně nedostupný.",
        [503] = "Server je dočasně nedostupný.",
    };

    // The frontend's one text for an unexpected error and for a failed connection (D-070).
    private const string DefaultErrorMessage = ApiServerError.Unexpected;
    private const string NetworkErrorMessage = ApiServerError.ConnectionFailed;

    public ApiErrorHandler(INotificationService notificationService)
    {
        _notificationService = notificationService;
    }

    public string GetErrorMessage(Exception exception)
    {
        return exception switch
        {
            ApiException<ProblemDetails> pdEx => ExtractProblemDetailsMessage(pdEx),
            ApiException apiEx => ApiServerError.TryGetMessage(apiEx) ?? GetErrorMessage(apiEx.StatusCode),
            FileDownloadException fdEx => ApiServerError.TryGetMessage(fdEx) ?? GetErrorMessage(fdEx.StatusCode),
            HttpRequestException => NetworkErrorMessage,
            TaskCanceledException => NetworkErrorMessage,
            _ => DefaultErrorMessage
        };
    }

    public string GetErrorMessage(int statusCode)
    {
        return StatusCodeMessages.TryGetValue(statusCode, out var message)
            ? message
            : DefaultErrorMessage;
    }

    public Dictionary<string, string[]> GetValidationErrors(Exception exception)
    {
        if (exception is not ApiException<ProblemDetails> pdEx)
            return new Dictionary<string, string[]>();

        return GetValidationErrors(pdEx.Result);
    }

    /// <summary>Field → messages from a validation ProblemDetails ("errors" member), empty when there are none.</summary>
    public static Dictionary<string, string[]> GetValidationErrors(ProblemDetails? problemDetails)
    {
        if (problemDetails?.Extensions == null)
            return new Dictionary<string, string[]>();

        if (!problemDetails.Extensions.TryGetValue("errors", out var errorsObj) || errorsObj == null)
            return new Dictionary<string, string[]>();

        return ParseValidationErrors(errorsObj);
    }

    public void HandleError(Exception exception)
    {
        var message = GetErrorMessage(exception);
        _notificationService.ShowError(message);
    }

    public bool IsNetworkError(Exception exception)
    {
        return exception is HttpRequestException or TaskCanceledException;
    }

    private static string ExtractProblemDetailsMessage(ApiException<ProblemDetails> exception)
    {
        // Detail or the service error { "error": "…" } (kept in Extensions by the client), then Title, then the status code
        var serverMessage = ApiServerError.TryGetMessage(exception);
        if (serverMessage != null)
            return serverMessage;

        var pd = exception.Result;

        // A model-validation problem: its title is the same English sentence for every field ("One or more validation
        // errors occurred."); the message of the first failing field says what to fix.
        var firstFieldMessage = GetValidationErrors(pd).Values.SelectMany(messages => messages).FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(firstFieldMessage))
            return firstFieldMessage;

        if (pd != null && !string.IsNullOrWhiteSpace(pd.Title))
            return pd.Title;

        return pd?.Status is { } status
            ? GetStatusCodeMessage(status)
            : GetStatusCodeMessage(exception.StatusCode);
    }

    private static string GetStatusCodeMessage(int statusCode)
    {
        return StatusCodeMessages.TryGetValue(statusCode, out var message)
            ? message
            : DefaultErrorMessage;
    }

    private static Dictionary<string, string[]> ParseValidationErrors(object errorsObj)
    {
        var result = new Dictionary<string, string[]>();

        try
        {
            if (errorsObj is JsonElement jsonElement && jsonElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in jsonElement.EnumerateObject())
                {
                    var errors = new List<string>();
                    if (property.Value.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in property.Value.EnumerateArray())
                        {
                            var text = item.GetString();
                            if (text != null)
                                errors.Add(text);
                        }
                    }
                    if (errors.Count > 0)
                        result[property.Name] = errors.ToArray();
                }
            }
        }
        catch
        {
            // If parsing fails, return empty - don't crash on malformed errors
        }

        return result;
    }
}
