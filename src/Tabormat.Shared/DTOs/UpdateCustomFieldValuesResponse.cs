namespace Tabormat.Shared.DTOs;

public class UpdateCustomFieldValuesResponse
{
    public Guid ApplicationId { get; set; }

    public List<CustomFieldValueItemResponse> Values { get; set; } = new();

    public DateTime UpdatedAt { get; set; }
}

public class CustomFieldValueItemResponse
{
    public Guid Id { get; set; }

    public Guid CustomFieldId { get; set; }

    public string? StringValue { get; set; }

    public decimal? NumberValue { get; set; }

    public DateTime? DateValue { get; set; }

    public bool? BoolValue { get; set; }

    /// <summary>Název nahraného souboru (stažení: <c>GET api/applications/{id}/custom-fields/{customFieldId}/file</c>).</summary>
    public string? FileName { get; set; }

    public string[]? MultiSelectValues { get; set; }
}
