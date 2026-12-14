namespace Tabormat.Shared.DTOs;

public class BulkEmailResponse
{
    public int RecipientCount { get; set; }
    public Guid EmailSendLogId { get; set; }
}
