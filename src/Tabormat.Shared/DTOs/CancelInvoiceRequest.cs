using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

public class CancelInvoiceRequest
{
    [MaxLength(500, ErrorMessage = "Důvod storna nesmí přesáhnout 500 znaků.")]
    public string? CancelReason { get; set; }
}
