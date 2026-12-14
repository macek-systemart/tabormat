namespace Tabormat.Application.Interfaces;

public interface ICurrentUserService
{
    Guid? UserId { get; }
    string? Email { get; }
    string? Role { get; }
    bool IsAuthenticated { get; }

    /// <summary>The signed-in user has the platform admin role (the role claim compared without regard to case).</summary>
    bool IsAdmin { get; }

    /// <summary>
    /// When the user entered the password the access token of this request follows from (UTC, the claim <c>auth_time</c>); null when the token carries none: it was
    /// renewed by a refresh token, was issued before the claim existed, or the claim is not a number. A missing or unreadable value is never a recent authentication.
    /// </summary>
    DateTime? AuthenticatedAt { get; }
}
