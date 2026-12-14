using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

public class CustomField
{
    public Guid Id { get; set; }

    public Guid CampId { get; set; }

    public CustomFieldType FieldType { get; set; }

    public string Label { get; set; } = string.Empty;

    public string? Description { get; set; }

    public bool IsRequired { get; set; } = false;

    /// <summary>
    /// A sensitive value (an allergy, a diagnosis, a medicine): the organizer marks the field, and no AI assistant gets its value through the MCP server (D-108,
    /// D-113); the organizer and the parent see it in the application as before. False for every field created before the flag existed.
    /// </summary>
    public bool IsSensitive { get; set; } = false;

    /// <summary>
    /// The parent may change the answer after sending the application, until the deadline of the event (D-143). False by default and for every field created before the flag existed; not
    /// available for a file question (a file is uploaded by its own call).
    /// </summary>
    public bool EditableAfterSubmit { get; set; } = false;

    public int SortOrder { get; set; } = 0;

    public int? ValidationMinLength { get; set; }

    public int? ValidationMaxLength { get; set; }

    public string? ValidationRegex { get; set; }

    public decimal? ValidationMinValue { get; set; }

    public decimal? ValidationMaxValue { get; set; }

    public DateTime? ValidationMinDate { get; set; }

    public DateTime? ValidationMaxDate { get; set; }

    public int? ValidationMaxSelectCount { get; set; }

    public string[]? ValidationAllowedFileTypes { get; set; }

    public int? ValidationMaxFileSizeMB { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public Camp Camp { get; set; } = null!;

    public ICollection<CustomFieldOption> Options { get; set; } = new List<CustomFieldOption>();
}
