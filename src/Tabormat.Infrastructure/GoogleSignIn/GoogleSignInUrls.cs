using Microsoft.Extensions.Options;
using Tabormat.Application.Settings;

namespace Tabormat.Infrastructure.GoogleSignIn;

/// <summary>
/// The addresses of the sign-in with Google. The callback derives from <c>PublicUrls:Api</c> like the addresses of the OAuth sign-in (<c>OAuthUrls</c>): it is
/// the redirect URI the owner enters in the Google project, so it must be the very same string at the start and at the exchange of the code. The pages the
/// callback sends the browser to are pages of the SPA (<c>Frontend:BaseUrl</c>), and what they get travels in the fragment, which a browser never sends to a
/// server: the ticket is not in an access log or a <c>Referer</c>.
/// </summary>
public sealed class GoogleSignInUrls(IOptions<PublicUrlsSettings> publicUrls, IOptions<FrontendSettings> frontend)
{
    public const string CallbackPath = "/api/auth/google/callback";

    public string Callback => publicUrls.Value.Api + CallbackPath;

    private string Spa => frontend.Value.BaseUrl.TrimEnd('/');

    /// <summary>The page of the SPA that redeems the ticket of a finished callback.</summary>
    public string TicketPage(string ticket) => $"{Spa}/auth/google#ticket={Uri.EscapeDataString(ticket)}";

    /// <summary>The sign-in page with the reason of a refused sign-in (and the return address, so the next attempt keeps it).</summary>
    public string LoginError(string code, string? returnUrl) =>
        $"{Spa}/auth/login{(returnUrl is null ? string.Empty : "?returnUrl=" + Uri.EscapeDataString(returnUrl))}#google-error={Uri.EscapeDataString(code)}";

    /// <summary>The page "Heslo a účet" with the reason of a refused linking.</summary>
    public string AccountError(string code) => $"{Spa}/auth/change-password#google-error={Uri.EscapeDataString(code)}";
}
