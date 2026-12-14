using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

public class RefundPaymentRequest
{
    /// <summary>
    /// The payment to refund (D-053: an invoice takes several). Without it the newest paid payment of the invoice is
    /// refunded.
    /// </summary>
    public Guid? PaymentId { get; set; }

    [MaxLength(500, ErrorMessage = "Důvod vrácení nesmí přesáhnout 500 znaků.")]
    public string? RefundReason { get; set; }
}
