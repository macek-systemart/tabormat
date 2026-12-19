namespace Tabormat.Shared.DTOs;

/// <summary>
/// How parents sign in besides the e-mail and the password, as the owner set it (<c>GET</c>, <c>PUT</c> and <c>DELETE api/instance/sign-in</c>). The client secret
/// is never sent, only whether one is stored (<see cref="HasGoogleClientSecret"/>).
/// </summary>
public class SignInSettingsResponse
{
    /// <summary>The client ID of the organization's Google project; null while none is saved.</summary>
    public string? GoogleClientId { get; set; }

    public bool HasGoogleClientSecret { get; set; }

    /// <summary>The address Google sends the browser back to: the owner enters it in the Google project as an authorized redirect URI.</summary>
    public string GoogleRedirectUri { get; set; } = string.Empty;

    /// <summary>False when the instance has no key for the secrets (<c>MailSecrets:Key</c>): nothing can be saved and the page says so.</summary>
    public bool SecretsConfigured { get; set; }

    /// <summary>Parents can sign in with Google now: both values are saved, the key is there and the instance is not the public demo.</summary>
    public bool GoogleEnabled { get; set; }
}
