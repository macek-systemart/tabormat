using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

public class RecordPaymentRequest
{
    [Required]
    [Range(0.01, double.MaxValue, ErrorMessage = "Částka musí být větší než nula.")]
    public decimal Amount { get; set; }

    public DateTime? PaidAt { get; set; }
}
