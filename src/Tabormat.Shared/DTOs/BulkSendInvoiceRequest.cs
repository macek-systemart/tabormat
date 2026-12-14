using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

public class BulkSendInvoiceRequest
{
    [Required]
    [MinLength(1)]
    public List<Guid> InvoiceIds { get; set; } = new();
}
