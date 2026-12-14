using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class SendInvoiceResponse
{
    public Guid InvoiceId { get; set; }
    public Guid ApplicationId { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Currency { get; set; } = string.Empty;
    public DateTime DueDate { get; set; }
    public string? VariableSymbol { get; set; }
    public InvoiceStatus Status { get; set; }
    public DateTime? SentAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
