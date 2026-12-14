using Microsoft.AspNetCore.Mvc;

namespace Tabormat.Api.Controllers;

/// <summary>
/// The HTTP answer to a refusal of a service (<c>(result, error, statusCode)</c> or <c>(error, statusCode)</c>, ARCHITECTURE
/// §3.4): the status code of the service as it is, always with the body <c>{ "error": "…" }</c> (403 included). A code that
/// is not an error code is a bug of the service and becomes 500; no code is turned into 400 by the controller (audit A6).
/// </summary>
public static class ServiceResults
{
    public static ObjectResult ServiceError(this ControllerBase controller, string? error, int statusCode) =>
        controller.StatusCode(
            statusCode is >= StatusCodes.Status400BadRequest and <= 599 ? statusCode : StatusCodes.Status500InternalServerError,
            new { error });
}
