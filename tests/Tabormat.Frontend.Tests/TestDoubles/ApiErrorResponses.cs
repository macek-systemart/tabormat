using System.Text.Json;
using Tabormat.Frontend.ApiClient;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>
/// API error exceptions shaped exactly like the NSwag client throws them (see <c>ApiServerErrorTests</c>, which pins the
/// shape against the real <see cref="TabormatApiClient"/>): for a status code declared in the contract the body is
/// deserialized into <see cref="ProblemDetails"/> and <see cref="ApiException.Response"/> stays empty, so a service
/// error <c>{ "error": "…" }</c> is only in <see cref="ProblemDetails.Extensions"/>.
/// </summary>
public static class ApiErrorResponses
{
    private static readonly JsonSerializerOptions ClientJsonOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>A 400 model-validation problem: English title plus <c>errors</c> (field → messages).</summary>
    public static ApiException<ProblemDetails> ValidationProblem(params (string Field, string Message)[] errors)
    {
        var body = JsonSerializer.Serialize(new
        {
            title = "One or more validation errors occurred.",
            status = 400,
            errors = errors.GroupBy(e => e.Field).ToDictionary(g => g.Key, g => g.Select(e => e.Message).ToArray())
        });
        var problem = JsonSerializer.Deserialize<ProblemDetails>(body, ClientJsonOptions)!;
        return new ApiException<ProblemDetails>("Bad Request", 400, string.Empty,
            new Dictionary<string, IEnumerable<string>>(), problem, null!);
    }

    /// <summary>A declared status code answered by a controller with <c>{ "error": message }</c>.</summary>
    public static ApiException<ProblemDetails> ServiceError(int statusCode, string message)
    {
        var body = JsonSerializer.Serialize(new { error = message });
        var problem = JsonSerializer.Deserialize<ProblemDetails>(body, ClientJsonOptions)!;
        return new ApiException<ProblemDetails>("Bad Request", statusCode, string.Empty,
            new Dictionary<string, IEnumerable<string>>(), problem, null!);
    }
}
