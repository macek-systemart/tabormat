using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

public class UploadApplicationDocumentRequest
{
    [Required]
    public Guid RequiredDocumentId { get; set; }
}
