using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class GetApplicationCustomFieldValuesResponse
{
    public Guid ApplicationId { get; set; }

    public List<ApplicationCustomFieldValueItem> Values { get; set; } = new();
}

public class ApplicationCustomFieldValueItem
{
    public Guid CustomFieldId { get; set; }

    public string CustomFieldLabel { get; set; } = string.Empty;

    public CustomFieldType FieldType { get; set; }

    /// <summary>The field is marked sensitive by the organizer (<c>CustomField.IsSensitive</c>): the value stays in the application, the AI assistants never get it (D-108).</summary>
    public bool IsSensitive { get; set; }

    [SensitiveData(When = nameof(IsSensitive))]
    public string? StringValue { get; set; }

    [SensitiveData(When = nameof(IsSensitive))]
    public decimal? NumberValue { get; set; }

    [SensitiveData(When = nameof(IsSensitive))]
    public DateTime? DateValue { get; set; }

    [SensitiveData(When = nameof(IsSensitive))]
    public bool? BoolValue { get; set; }

    /// <summary>Název nahraného souboru (stažení: <c>GET api/applications/{id}/custom-fields/{customFieldId}/file</c>).</summary>
    [SensitiveData(When = nameof(IsSensitive))]
    public string? FileName { get; set; }

    [SensitiveData(When = nameof(IsSensitive))]
    public string[]? MultiSelectValues { get; set; }

    /// <summary>
    /// Select / MultiSelect: labels of the chosen options in the order of the stored values (what a person reads);
    /// an option that no longer exists keeps its stored value. <c>null</c> for other types or an empty answer.
    /// </summary>
    [SensitiveData(When = nameof(IsSensitive))]
    public string[]? SelectedOptionLabels { get; set; }
}
