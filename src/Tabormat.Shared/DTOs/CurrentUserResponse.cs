using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class CurrentUserResponse
{
    public Guid UserId { get; set; }
    public string Email { get; set; } = string.Empty;
    public UserRole Role { get; set; }
    public Guid? OrganizerId { get; set; }
    public string? OrganizerName { get; set; }
    public TeamRole? TeamRole { get; set; }
    public string? TeamMemberName { get; set; }

    /// <summary>Types of the events of the user's context, see <see cref="LoginResponse.EventTypes"/> (D-092).</summary>
    public List<EventType>? EventTypes { get; set; }
}
