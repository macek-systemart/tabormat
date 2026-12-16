using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Auth;

/// <summary>
/// The address of the login with an account of the public demo filled in. It names the account only: the login takes the password from the accounts the
/// demo publishes (<see cref="DemoInfoResponse"/>), so no password stands in an address, a history or an access log.
/// </summary>
public static class DemoLogin
{
    /// <summary>The query parameter with the e-mail of the demo account; the login ignores an e-mail the demo does not publish.</summary>
    public const string AccountParameter = "demoAccount";

    /// <param name="account">The account to fill in.</param>
    /// <param name="returnUrl">Where to go after the sign-in; an unsafe address or a page for visitors only is left out.</param>
    public static string UrlFor(DemoAccountResponse account, string? returnUrl = null)
    {
        var url = $"/auth/login?{AccountParameter}={Uri.EscapeDataString(account.Email)}";
        return PostLoginRedirect.ReturnTarget(returnUrl) is { } target ? $"{url}&returnUrl={Uri.EscapeDataString(target)}" : url;
    }
}
