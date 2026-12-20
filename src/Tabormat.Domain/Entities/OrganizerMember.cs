using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

/// <summary>One account belongs to one team. The owner is Organizer.UserId, never a membership.</summary>
public class OrganizerMember
{
    public Guid UserId { get; set; }
    public Guid OrganizerId { get; set; }
    public TeamRole Role { get; set; }
    public string FullName { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public User User { get; set; } = null!;
}
