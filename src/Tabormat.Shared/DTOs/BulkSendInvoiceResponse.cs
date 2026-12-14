namespace Tabormat.Shared.DTOs;

public class BulkSendInvoiceResponse
{
    public int TotalRequested { get; set; }
    public int SuccessCount { get; set; }
    public int FailureCount { get; set; }
    public List<BulkSendInvoiceItemResult> Results { get; set; } = new();
}

public class BulkSendInvoiceItemResult
{
    public Guid InvoiceId { get; set; }
    public bool Success { get; set; }
    public string? Error { get; set; }
    public string? InvoiceNumber { get; set; }
}
