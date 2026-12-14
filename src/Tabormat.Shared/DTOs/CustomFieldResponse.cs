using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class CustomFieldResponse
{
    public Guid Id { get; set; }
    public Guid CampId { get; set; }
    public CustomFieldType FieldType { get; set; }
    public string Label { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsRequired { get; set; }

    /// <summary>A sensitive value the AI assistants never get (D-108); the organizer sets it in the editor of the fields.</summary>
    public bool IsSensitive { get; set; }

    /// <summary>The parent may change the answer after sending the application, until the deadline of the event (D-143).</summary>
    public bool EditableAfterSubmit { get; set; }
    public int SortOrder { get; set; }

    // Text validation
    public int? ValidationMinLength { get; set; }
    public int? ValidationMaxLength { get; set; }
    public string? ValidationRegex { get; set; }

    // Number validation
    public decimal? ValidationMinValue { get; set; }
    public decimal? ValidationMaxValue { get; set; }

    // Date validation
    public DateTime? ValidationMinDate { get; set; }
    public DateTime? ValidationMaxDate { get; set; }

    // Select/MultiSelect validation
    public int? ValidationMaxSelectCount { get; set; }

    // File validation
    public string[]? ValidationAllowedFileTypes { get; set; }
    public int? ValidationMaxFileSizeMB { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    // Options for Select/MultiSelect
    public List<CustomFieldOptionResponse>? Options { get; set; }
}

public class CustomFieldOptionResponse
{
    public Guid Id { get; set; }
    public string Value { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public bool IsActive { get; set; }
}
