using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

public class BulkGenerateInvoiceRequest
{
    [Required]
    [MinLength(1)]
    public List<Guid> ApplicationIds { get; set; } = new();

    public DateTime? IssueDate { get; set; }
    public DateTime? DueDate { get; set; }
}
