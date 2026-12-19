namespace Tabormat.Application.Security;

/// <summary>
/// A sign-in is recent when the session follows from one (a password entered, or a sign-in with Google) not longer ago than <see cref="Window"/> (the claim
/// <c>auth_time</c>, <c>ICurrentUserService.AuthenticatedAt</c>). The approval of an AI application asks for it, and an account without a password, which has
/// no password to confirm a step with, gets its deletion, its first password and its linkings only with it.
/// </summary>
public static class RecentSignIn
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    /// <summary>No time at all (a token renewed by its refresh token) is never recent.</summary>
    public static bool Is(DateTime? authenticatedAt, DateTime now) => authenticatedAt is { } at && now - at <= Window;
}
