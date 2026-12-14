namespace Tabormat.Shared.DTOs;

public class GenerateInvoiceRequest
{
    public DateTime? IssueDate { get; set; }
    public DateTime? DueDate { get; set; }
    public bool Replace { get; set; }
}
