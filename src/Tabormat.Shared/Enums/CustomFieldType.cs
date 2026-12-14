using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

[JsonConverter(typeof(JsonStringEnumConverter<CustomFieldType>))]
public enum CustomFieldType
{
    ShortText,
    LongText,
    Number,
    Date,
    Select,
    MultiSelect,
    Checkbox,
    File
}
