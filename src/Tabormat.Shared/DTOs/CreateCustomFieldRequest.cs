using System.ComponentModel.DataAnnotations;
using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class CreateCustomFieldRequest
{
    [Required]
    [EnumDataType(typeof(CustomFieldType), ErrorMessage = "Neplatný typ pole.")]
    public CustomFieldType? FieldType { get; set; }

    [Required]
    [StringLength(100, MinimumLength = 1)]
    public string Label { get; set; } = string.Empty;

    [StringLength(500)]
    public string? Description { get; set; }

    public bool IsRequired { get; set; } = false;

    /// <summary>A sensitive value the AI assistants never get (D-108).</summary>
    public bool IsSensitive { get; set; } = false;

    /// <summary>The parent may change the answer after sending the application, until the deadline of the event (D-143); not for a file question.</summary>
    public bool EditableAfterSubmit { get; set; } = false;

    public int SortOrder { get; set; } = 0;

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

    // Options for Select/MultiSelect
    public List<CustomFieldOptionDto>? Options { get; set; }
}
