using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

public class TeamInvitation
{
    public Guid Id { get; set; }
    public Guid OrganizerId { get; set; }
    public string Email { get; set; } = string.Empty;
    public TeamRole Role { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }

    /// <summary>A return requires the original account and its password. A new invitation cannot become a return or vice versa.</summary>
    public Guid? ReturningUserId { get; set; }
}
