using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

[JsonConverter(typeof(JsonStringEnumConverter<DocumentType>))]
public enum DocumentType
{
    Jine,
    ZdravotniPosudek
}
