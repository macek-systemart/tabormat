namespace Tabormat.Application.Authorization;

/// <summary>
/// The outcome of a <see cref="ResourceAccess"/> check in the shape of the service results (ARCHITECTURE §3.4): allowed, or
/// refused with the status code (403, or 404 where the resource must not reveal itself) and the Czech message of the answer.
/// </summary>
public readonly record struct AccessCheck(string? Error, int StatusCode)
{
    public static AccessCheck Allowed { get; } = new(null, 200);

    public bool IsDenied => Error is not null;

    public static AccessCheck Forbidden(string error) => new(error, 403);

    public static AccessCheck NotFound(string error) => new(error, 404);
}
