namespace Tabormat.Shared.DTOs;

public class BulkGenerateInvoiceResponse
{
    public int TotalRequested { get; set; }
    public int SuccessCount { get; set; }
    public int FailureCount { get; set; }
    public List<BulkGenerateInvoiceItemResult> Results { get; set; } = new();
}

public class BulkGenerateInvoiceItemResult
{
    public Guid ApplicationId { get; set; }
    public bool Success { get; set; }
    public string? Error { get; set; }
    public Guid? InvoiceId { get; set; }
    public string? InvoiceNumber { get; set; }
}
