using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class SubmitApplicationResponse
{
    public Guid ApplicationId { get; set; }
    public Guid CampId { get; set; }
    public ApplicationStatus Status { get; set; }
    public DateTime SubmittedAt { get; set; }
}
