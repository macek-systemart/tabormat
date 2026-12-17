namespace Tabormat.Shared.DTOs;

/// <summary>The new session after a change of the password, and what the change did not end.</summary>
public class ChangePasswordResponse : LoginResponse
{
    /// <summary>The keys of the REST API of the account that still work: a new password does not revoke them, so the page reminds their owner.</summary>
    public int WorkingApiKeys { get; set; }
}
