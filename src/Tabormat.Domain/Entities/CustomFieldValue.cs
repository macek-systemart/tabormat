namespace Tabormat.Domain.Entities;

public class CustomFieldValue
{
    public Guid Id { get; set; }

    public Guid ApplicationId { get; set; }

    public Guid CustomFieldId { get; set; }

    public string? StringValue { get; set; }

    public decimal? NumberValue { get; set; }

    public DateTime? DateValue { get; set; }

    public bool? BoolValue { get; set; }

    public string? FileValue { get; set; }

    public string[]? MultiSelectValues { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public Application Application { get; set; } = null!;

    public CustomField CustomField { get; set; } = null!;
}
