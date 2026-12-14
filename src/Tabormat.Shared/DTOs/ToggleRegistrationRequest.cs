using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

public class ToggleRegistrationRequest
{
    [Required]
    public bool IsOpen { get; set; }
}
