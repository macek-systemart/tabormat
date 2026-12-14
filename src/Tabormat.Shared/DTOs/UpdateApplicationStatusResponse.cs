using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class UpdateApplicationStatusResponse
{
    public Guid ApplicationId { get; set; }
    public Guid CampId { get; set; }
    public ApplicationStatus Status { get; set; }
    public string? RejectionReason { get; set; }
    public DateTime UpdatedAt { get; set; }
}
