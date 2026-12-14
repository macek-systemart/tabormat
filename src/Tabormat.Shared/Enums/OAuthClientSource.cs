using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>How an OAuth client of the MCP server became known (D-108): a dynamic registration, or a client ID metadata document (the client_id is its https URL).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<OAuthClientSource>))]
public enum OAuthClientSource
{
    Dcr,
    Cimd
}
