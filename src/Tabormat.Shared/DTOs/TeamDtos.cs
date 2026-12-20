using System.ComponentModel.DataAnnotations;
using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class TeamResponse
{
    public string OwnerEmail { get; set; } = string.Empty;
    public List<TeamMemberResponse> Members { get; set; } = [];
    public List<TeamInvitationResponse> Invitations { get; set; } = [];
}

public class TeamMemberResponse
{
    public Guid UserId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public TeamRole Role { get; set; }
}

public class TeamInvitationResponse
{
    public Guid Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public TeamRole Role { get; set; }
    public DateTime ExpiresAt { get; set; }
}

public class InviteTeamMemberRequest
{
    [Required, MaxLength(256)]
    public string Email { get; set; } = string.Empty;

    [Required, EnumDataType(typeof(TeamRole), ErrorMessage = "Vyberte roli Vedoucí nebo Náhled.")]
    public TeamRole? Role { get; set; }
}

public class ChangeTeamRoleRequest
{
    [Required, EnumDataType(typeof(TeamRole), ErrorMessage = "Vyberte roli Vedoucí nebo Náhled.")]
    public TeamRole? Role { get; set; }
}

public class ValidateTeamInvitationRequest
{
    [Required, MaxLength(128)]
    public string Token { get; set; } = string.Empty;
}

public class TeamInvitationStatusResponse
{
    public bool IsValid { get; set; }
    public bool IsReturning { get; set; }
    public string? OrganizationName { get; set; }
    public TeamRole? Role { get; set; }
}

public class AcceptTeamInvitationRequest
{
    [Required, MaxLength(128)]
    public string Token { get; set; } = string.Empty;

    [MaxLength(150, ErrorMessage = "Jméno může mít nejvýše 150 znaků.")]
    public string? FullName { get; set; }

    [Required, MinLength(8, ErrorMessage = "Heslo musí mít alespoň 8 znaků.")]
    public string Password { get; set; } = string.Empty;
}
