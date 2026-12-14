using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>What a tool of the MCP server does with the data, as the page of the tools labels it: it reads, it writes, or it only proposes a change that a person uses.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<McpToolAccess>))]
public enum McpToolAccess
{
    /// <summary>Only reads.</summary>
    Read,

    /// <summary>Changes data at once (with the access to write the user granted).</summary>
    Write,

    /// <summary>Saves a proposal or a draft that a person uses in the application (or that is applied at once when the owner turned the automatic use on).</summary>
    Propose,
}
