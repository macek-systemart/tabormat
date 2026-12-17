namespace Tabormat.Shared.DTOs;

/// <summary>The result of a reset of the password by the e-mailed link, and what the reset did not end.</summary>
public class ResetPasswordResponse
{
    /// <inheritdoc cref="MessageResponse.Message"/>
    public string Message { get; set; } = string.Empty;

    /// <inheritdoc cref="ChangePasswordResponse.WorkingApiKeys"/>
    public int WorkingApiKeys { get; set; }
}
