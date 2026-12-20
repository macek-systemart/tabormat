using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class LoginResponse
{
    public string Token { get; set; } = string.Empty;
    public string RefreshToken { get; set; } = string.Empty;
    public Guid UserId { get; set; }
    public string Email { get; set; } = string.Empty;
    public UserRole Role { get; set; }
    public Guid? OrganizerId { get; set; }
    public string? FullName { get; set; }
    public TeamRole? TeamRole { get; set; }

    /// <summary>
    /// Types of the events of the user's context (D-092): an organizer's own events, every event of the platform for the
    /// admin; null for a parent (his context is the public catalog and his applications). Empty means a known empty
    /// context, null an unknown one. The frontend names its menu and summaries after it ("Tábory" or "Akce").
    /// </summary>
    public List<EventType>? EventTypes { get; set; }
}
