namespace Tabormat.Domain.Entities;

public class EmailSendLog
{
    public Guid Id { get; set; }
    public Guid CampId { get; set; }
    public Guid SentByUserId { get; set; }
    public Guid? EmailTemplateId { get; set; }
    public string Subject { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string? FiltersJson { get; set; }
    public string? ApplicationIdsJson { get; set; }
    public int RecipientCount { get; set; }
    public DateTime SentAt { get; set; }
    public DateTime CreatedAt { get; set; }

    // Navigation properties
    public Camp Camp { get; set; } = null!;
    public User SentByUser { get; set; } = null!;
    public EmailTemplate? EmailTemplate { get; set; }
}
