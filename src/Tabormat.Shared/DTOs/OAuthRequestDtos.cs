using System.ComponentModel.DataAnnotations;
using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>
/// An AI client that wants access to the account of the signed-in user (D-108): what the consent page <c>/pripojeni-ai</c> shows before the user decides.
/// The page never shows or sends the id of the request anywhere but to the API.
/// </summary>
public class OAuthRequestResponse
{
    /// <summary>The name the client gave itself (cleaned of control characters); anybody can register any name, so the page shows the address next to it.</summary>
    public string ClientName { get; set; } = string.Empty;

    /// <summary>How the client became known: a dynamic registration, or a metadata document at an https address (<see cref="ClientUri"/> is its home page).</summary>
    public OAuthClientSource Source { get; set; }

    /// <summary>The home page the client gave (https), or null.</summary>
    public string? ClientUri { get; set; }

    /// <summary>
    /// The host of the metadata document of a client that is known by one (the host of its <c>client_id</c>), null for a client that registered itself. This
    /// is where the name and the home page above came from, so it is what the user is asked to recognize.
    /// </summary>
    public string? ClientIdHost { get; set; }

    /// <summary>
    /// The client is the one of a vendor Tabormat knows: its metadata document is at a host of <c>Mcp:VerifiedClientHosts</c> (an exact match). Every other
    /// client, whatever it calls itself, is unverified and the page must say so.
    /// </summary>
    public bool VerifiedVendor { get; set; }

    /// <summary>
    /// The client is not verified, yet its name is that of a known vendor (Claude, ChatGPT, OpenAI, Anthropic, Tabormat; lookalike letters of other alphabets count)
    /// or of the organization of the instance: the pattern of an application that poses as one to be trusted. The page warns about it more strongly than about any other unverified client. Not set for a
    /// client whose code goes to the callback of the very vendor it is named after (it could not use the code anywhere else); that one is only unverified (D-118).
    /// </summary>
    public bool UnverifiedVendorName { get; set; }

    /// <summary>The vendor the name claims, as the page names it (<c>Claude</c>, <c>ChatGPT</c>, <c>Tabormat</c>, or the short name or the name of the organization of the instance); null when <see cref="UnverifiedVendorName"/> is not set.</summary>
    public string? NamedVendor { get; set; }

    /// <summary>The host the user returns to after the decision (and the code is sent to).</summary>
    public string RedirectHost { get; set; } = string.Empty;

    /// <summary>The widest access the client asks for; the user can only narrow it.</summary>
    public McpAccess RequestedAccess { get; set; }

    /// <summary>The role of the signed-in user, which the client will act in.</summary>
    public UserRole UserRole { get; set; }

    /// <summary>The e-mail of the account the client would be connected to, so a user who is signed in as somebody else than he thinks sees it before he approves.</summary>
    public string UserEmail { get; set; } = string.Empty;

    public DateTime ExpiresAt { get; set; }

    /// <summary>
    /// The sign-in of the user is not a recent one (the password was entered more than 15 minutes ago, or the session was renewed since), so approving
    /// asks for the password of the account (D-119). The page shows the password field at once instead of finding out at the click.
    /// </summary>
    public bool PasswordRequired { get; set; }

    /// <summary>
    /// The account has no password (it was made by the sign-in with Google) and the sign-in is not a recent one: approving needs a new sign-in, so the page
    /// offers „Přihlásit se znovu“ instead of the password field.
    /// </summary>
    public bool SignInAgainRequired { get; set; }
}

/// <summary>The decision of the user: the access to give (never more than the client asked for) and, when the sign-in is not a recent one, the password.</summary>
public class ApproveOAuthRequest
{
    [Required(ErrorMessage = "Vyberte oprávnění.")]
    public McpAccess? Access { get; set; }

    /// <summary>
    /// The password of the account. Read only when the sign-in is not a recent one (<see cref="OAuthRequestResponse.PasswordRequired"/>): a recent sign-in
    /// approves without it and a password sent along is not looked at. Checked like the password of a login (the same counters and lockout).
    /// </summary>
    [StringLength(512, ErrorMessage = "Heslo je příliš dlouhé.")]
    public string? Password { get; set; }
}

/// <summary>Where the browser goes next: the redirect address of the client with the code (approval) or the error (denial), the state and the issuer.</summary>
public class OAuthRedirectResponse
{
    public string RedirectUrl { get; set; } = string.Empty;
}

/// <summary>
/// An AI client the user has connected (D-108): what the user sees in "my connected applications". The name, the verification, the source and the host of the return
/// are the snapshot of the consent (D-120): what the user approved, not what the client or the list of verified hosts says today.
/// </summary>
public class McpGrantResponse
{
    public Guid Id { get; set; }

    public string ClientName { get; set; } = string.Empty;

    public OAuthClientSource Source { get; set; }

    public string? ClientUri { get; set; }

    /// <summary>The client was the one of a vendor Tabormat knew when consenting (the host of its metadata document was on <c>Mcp:VerifiedClientHosts</c>).</summary>
    public bool VerifiedVendor { get; set; }

    /// <summary>The host of the metadata document the client was known by when consenting; null for a client that registered itself.</summary>
    public string? ClientIdHost { get; set; }

    /// <summary>
    /// The host the code of the consent was sent to (a host of this computer is <c>localhost</c>, <c>127.0.0.1</c> or <c>::1</c>): the host of the address of that very
    /// authorization, so a list of one (a list since the first version of the page, which showed every address the client had registered), empty only where the host could not be read.
    /// </summary>
    public List<string> ReturnHosts { get; set; } = [];

    public McpAccess Access { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>When the connection ends for good (180 days after the consent, whatever its use); the application has to be connected again after it.</summary>
    public DateTime ValidUntil { get; set; }

    /// <summary>The last time the client used the connection (rounded to a few minutes); null = never.</summary>
    public DateTime? LastUsedAt { get; set; }
}
