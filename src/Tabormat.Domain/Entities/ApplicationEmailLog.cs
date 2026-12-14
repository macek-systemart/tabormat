using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

public class ApplicationEmailLog
{
    public Guid Id { get; set; }

    public Guid ApplicationId { get; set; }

    public string Subject { get; set; } = string.Empty;

    public string BodyPreview { get; set; } = string.Empty;

    public ApplicationEmailType EmailType { get; set; }

    public DateTime SentAt { get; set; }

    public Guid? SentByUserId { get; set; }

    public string? TemplateCode { get; set; }

    /// <summary>
    /// <c>EmailMessage.MessageId</c> of the queued message (its Message-Id header is derived from it, D-090). An e-mail
    /// to a parent covering several applications (bulk) is one message, so its rows share the id; null for older rows.
    /// </summary>
    public Guid? EmailMessageId { get; set; }

    /// <summary>
    /// What the e-mail worker reported about the message (D-097). A new row starts <see cref="EmailDeliveryStatus.Queued"/>; the reports are best
    /// effort, so it can stay so; rows from before the reports are <see cref="EmailDeliveryStatus.Unknown"/> (the database default, the first member of the enum).
    /// </summary>
    public EmailDeliveryStatus DeliveryStatus { get; set; } = EmailDeliveryStatus.Queued;

    /// <summary>The id the SMTP server answered with (Amazon SES replaces our Message-ID with it, D-089); replies name it in In-Reply-To. Null when the server gave none.</summary>
    public string? ProviderMessageId { get; set; }

    // Navigation properties
    public Application Application { get; set; } = null!;

    public User? SentByUser { get; set; }
}
