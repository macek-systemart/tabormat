namespace Tabormat.Domain.Entities;

public class CustomFieldOption
{
    public Guid Id { get; set; }

    public Guid CustomFieldId { get; set; }

    public string Value { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;

    public int SortOrder { get; set; } = 0;

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; }

    public CustomField CustomField { get; set; } = null!;
}
