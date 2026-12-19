namespace Tabormat.Shared.DTOs;

/// <summary>
/// The OAuth client of the organization's Google project (<c>PUT api/instance/sign-in</c>). The client ID is required and is Google's
/// (<c>….apps.googleusercontent.com</c>); a client secret left empty keeps the stored one, so the page never needs it back.
/// </summary>
public class UpdateSignInSettingsRequest
{
    public string? GoogleClientId { get; set; }

    public string? GoogleClientSecret { get; set; }
}
