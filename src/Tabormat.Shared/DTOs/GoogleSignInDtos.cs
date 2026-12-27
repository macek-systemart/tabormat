using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

/// <summary>The start of a sign-in with Google: where to come back after it (a path of the application; anything else is dropped).</summary>
public class GoogleSignInStartRequest
{
    [StringLength(2000)]
    public string? ReturnUrl { get; set; }
}

/// <summary>
/// Where to send the browser (Google's page with the state, the nonce and the PKCE challenge of this sign-in) and the binding the page keeps in the session
/// storage of the tab: the ticket the callback hands back is redeemed only together with it, so a link that ends in somebody else's browser signs nobody in.
/// </summary>
public class GoogleSignInStartResponse
{
    public string AuthorizationUrl { get; set; } = string.Empty;

    public string Binding { get; set; } = string.Empty;
}

/// <summary>The ticket from the fragment of the page the callback sent the browser to, and the binding the tab kept from the start.</summary>
public class GoogleSignInCompleteRequest
{
    public RegistrationConfirmation? Confirmation { get; set; }

    [Required]
    [StringLength(100)]
    public string Ticket { get; set; } = string.Empty;

    [Required]
    [StringLength(100)]
    public string Binding { get; set; } = string.Empty;
}

/// <summary>A finished sign-in with Google: the session like after a login, and the path to return to (null = the home of the role).</summary>
public class GoogleSignInCompleteResponse : LoginResponse
{
    public string? ReturnUrl { get; set; }
}

/// <summary>How the signed-in user signs in: with a password, with Google, with passkeys, and whether the session is recent enough for the steps that need it.</summary>
public class SignInMethodsResponse
{
    /// <summary>The account has a password of its own (false for an account made by the sign-in with Google until a password is set).</summary>
    public bool HasPassword { get; set; }

    /// <summary>A Google account is linked.</summary>
    public bool GoogleLinked { get; set; }

    /// <summary>The instance has the sign-in with Google on and the account may use it (a parent).</summary>
    public bool GoogleAvailable { get; set; }

    /// <summary>The session follows from a sign-in in the last 15 minutes: an account without a password deletes itself, sets a password or approves an AI application only then.</summary>
    public bool RecentSignIn { get; set; }

    /// <summary>The account may add passkeys: a parent, not on the public demo.</summary>
    public bool PasskeysAvailable { get; set; }

    /// <summary>The passkeys of the account, the oldest first.</summary>
    public List<PasskeyResponse> Passkeys { get; set; } = [];
}

/// <summary>The first password of an account made by the sign-in with Google.</summary>
public class SetPasswordRequest
{
    [Required]
    [MinLength(8, ErrorMessage = "Heslo musí mít alespoň 8 znaků.")]
    public string NewPassword { get; set; } = string.Empty;
}
