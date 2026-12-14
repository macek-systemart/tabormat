using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class ApplicationEmailLogResponse
{
    public Guid Id { get; set; }

    public string Subject { get; set; } = string.Empty;

    public string BodyPreview { get; set; } = string.Empty;

    public ApplicationEmailType EmailType { get; set; }

    public DateTime SentAt { get; set; }

    public string? SentByUserName { get; set; }

    public string? TemplateCode { get; set; }

    /// <summary>What the e-mail worker reported about the message (D-097); <c>Queued</c> can stay for good, <c>Unknown</c> is a row from before the reports.</summary>
    public EmailDeliveryStatus DeliveryStatus { get; set; }
}
