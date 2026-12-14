using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>What an AI client may do with the account (D-108): only read, or read and write. Scope <c>tabormat.write</c> includes <c>tabormat.read</c>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<McpAccess>))]
public enum McpAccess
{
    Read,
    Write
}
