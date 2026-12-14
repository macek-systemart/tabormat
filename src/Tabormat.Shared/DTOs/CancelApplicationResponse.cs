using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class CancelApplicationResponse
{
    public Guid ApplicationId { get; set; }
    public Guid CampId { get; set; }
    public ApplicationStatus Status { get; set; }
    public DateTime UpdatedAt { get; set; }
}
