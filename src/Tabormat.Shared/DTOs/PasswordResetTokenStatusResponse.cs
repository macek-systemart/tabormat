namespace Tabormat.Shared.DTOs;

/// <summary>
/// Whether the e-mailed password reset link can still be used (B-030). Invalid covers an unknown, used and expired
/// token alike: the answer does not say why.
/// </summary>
public class PasswordResetTokenStatusResponse
{
    public bool IsValid { get; set; }
}
