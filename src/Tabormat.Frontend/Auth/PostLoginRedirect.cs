using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Auth;

/// <summary>
/// Where a signed-in user lands after login, and where one who opens a sign-in page while already signed in is sent: a safe
/// <c>returnUrl</c>, otherwise the home page of the role. A return URL that is itself a page for visitors without an account
/// (login, registration, forgot/reset password, the e-mail verification link) is ignored: logging in "back to the login page"
/// left the filled form on screen.
/// </summary>
public static class PostLoginRedirect
{
    private static readonly string[] VisitorPages =
        ["/auth/login", "/auth/register", "/auth/forgot-password", "/auth/reset-password", "/auth/accept-invitation", "/auth/verify-email", "/auth/google"];

    /// <summary>The safe local return URL, or null when there is none or it points at a visitor-only page.</summary>
    public static string? ReturnTarget(string? returnUrl)
    {
        if (SafeReturnUrl.OrNull(returnUrl) is not { } url)
        {
            return null;
        }

        var path = url.Split('?', '#')[0].TrimEnd('/');
        return VisitorPages.Contains(path, StringComparer.OrdinalIgnoreCase) ? null : url;
    }

    public const string TeamHome = "/organizer/camps";

    public static string HomeFor(string? role, TeamRole? teamRole = null) => role switch
    {
        "Organizer" => teamRole is null ? "/organizer/dashboard" : TeamHome,
        "Parent" => "/parent/camps",
        "Admin" => "/ai-asistent",
        _ => "/auth/login"
    };

    // A team member may be coming from an owner-only link. Always start in the shared list.
    public static string TargetFor(string? role, string? returnUrl, TeamRole? teamRole = null) =>
        teamRole is not null ? TeamHome : ReturnTarget(returnUrl) ?? HomeFor(role);
}
