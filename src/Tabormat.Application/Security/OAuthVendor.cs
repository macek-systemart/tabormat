namespace Tabormat.Application.Security;

/// <summary>
/// A name a client must not bear without proof (D-118): the vendors of the AI applications that connect to Tabormat, and Tabormat itself. A vendor is
/// vouched for by the callback of its own servers (<see cref="OAuthRedirectUriPolicy.VendorOfCallback"/>); Tabormat has no callback, so a client
/// that calls itself Tabormat is never vouched for. A client named after the organization of the instance is warned of the same way (<c>OAuthVendors.NamesInstance</c>).
/// </summary>
public enum OAuthVendor
{
    Claude,
    ChatGpt,
    Tabormat
}
