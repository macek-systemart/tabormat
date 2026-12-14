namespace Tabormat.Shared.DTOs;

public class UpdateCustomFieldValuesRequest
{
    public List<CustomFieldValueItemRequest> Values { get; set; } = new();
}

public class CustomFieldValueItemRequest
{
    public Guid CustomFieldId { get; set; }

    public object? Value { get; set; }
}
