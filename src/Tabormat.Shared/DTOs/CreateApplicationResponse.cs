using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class CreateApplicationResponse
{
    public Guid ApplicationId { get; set; }
    public Guid CampId { get; set; }
    public ApplicationStatus Status { get; set; }
}
