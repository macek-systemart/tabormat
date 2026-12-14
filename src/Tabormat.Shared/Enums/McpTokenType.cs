using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>The kind of an opaque OAuth credential of the MCP server (D-108): the one-time authorization code, the access token and the refresh token.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<McpTokenType>))]
public enum McpTokenType
{
    Code,
    Access,
    Refresh
}
