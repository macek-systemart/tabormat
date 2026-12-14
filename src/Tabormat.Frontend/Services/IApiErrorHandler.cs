using Tabormat.Frontend.ApiClient;

namespace Tabormat.Frontend.Services;

/// <summary>
/// Handles API errors by extracting messages from ProblemDetails and ApiException,
/// mapping HTTP status codes to Czech user-friendly messages, and showing toast notifications.
/// </summary>
public interface IApiErrorHandler
{
    /// <summary>
    /// Extracts a user-friendly Czech error message from an exception.
    /// Handles ApiException&lt;ProblemDetails&gt;, ApiException, HttpRequestException, and generic exceptions.
    /// </summary>
    string GetErrorMessage(Exception exception);

    /// <summary>
    /// Extracts a user-friendly Czech error message from an HTTP status code.
    /// </summary>
    string GetErrorMessage(int statusCode);

    /// <summary>
    /// Extracts validation errors from a ProblemDetails response (if any).
    /// Returns a dictionary of field name → error messages.
    /// </summary>
    Dictionary<string, string[]> GetValidationErrors(Exception exception);

    /// <summary>
    /// Handles an API exception: extracts the message and shows it via toast notification.
    /// </summary>
    void HandleError(Exception exception);

    /// <summary>
    /// Returns true if the exception represents a network/connectivity error.
    /// </summary>
    bool IsNetworkError(Exception exception);
}
