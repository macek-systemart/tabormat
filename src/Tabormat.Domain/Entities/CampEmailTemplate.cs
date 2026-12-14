namespace Tabormat.Domain.Entities;

public class CampEmailTemplate
{
    public Guid Id { get; set; }

    public Guid CampId { get; set; }

    public Guid EmailTemplateId { get; set; }

    public string Subject { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    public bool IsHtmlMode { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public Camp Camp { get; set; } = null!;

    public EmailTemplate EmailTemplate { get; set; } = null!;
}
