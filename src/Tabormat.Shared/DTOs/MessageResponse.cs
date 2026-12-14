namespace Tabormat.Shared.DTOs;

/// <summary>Success body that carries only a user-facing (Czech) message, e.g. after a password reset.</summary>
public class MessageResponse
{
    public string Message { get; set; } = string.Empty;
}
