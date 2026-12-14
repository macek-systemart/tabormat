namespace Tabormat.Shared.DTOs;

/// <summary>
/// The outcome of sending the owner the code through the new SMTP server. A server that did not deliver is a result, not an error of the request:
/// the wizard needs the <see cref="Category"/> to say what to change (<see cref="OwnSmtpFailureText"/>), and the text of the server is never in it.
/// </summary>
public class SetupSendCodeResponse
{
    /// <summary>The server took the message; the code is on its way to the owner's address.</summary>
    public bool Success { get; set; }

    /// <summary>Why the server failed (a category such as <c>AuthenticationFailed</c>); null on success.</summary>
    public string? Category { get; set; }

    /// <summary>Until when the code can be entered; set on success.</summary>
    public DateTime? ExpiresAt { get; set; }
}
