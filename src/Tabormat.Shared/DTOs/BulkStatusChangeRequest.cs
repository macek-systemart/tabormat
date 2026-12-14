using System.ComponentModel.DataAnnotations;
using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class BulkStatusChangeRequest
{
    [Required]
    [MinLength(1)]
    public List<Guid> ApplicationIds { get; set; } = new();

    [EnumDataType(typeof(ApplicationStatus), ErrorMessage = ApplicationStatusTransitions.InvalidTargetMessage)]
    public ApplicationStatus NewStatus { get; set; }

    [StringLength(500)]
    public string? RejectionReason { get; set; }

    [StringLength(1000)]
    public string? CompletionMessage { get; set; }
}
