using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>What a key of the REST API may do: only read, or read and write.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ApiKeyAccess>))]
public enum ApiKeyAccess
{
    Read,
    Write
}
