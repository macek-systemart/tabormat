namespace Tabormat.Shared.DTOs;

/// <summary>
/// The token of the e-mailed password reset link, in the body: it never goes into an address, which ends up in access logs and the history (B-155). A missing
/// token is an invalid link, not a bad request.
/// </summary>
public class ValidateResetPasswordTokenRequest
{
    public string? Token { get; set; }
}
