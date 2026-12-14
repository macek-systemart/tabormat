using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>Where a proposal of an AI assistant stands (D-123): it waits for a person, a person used it, or a person threw it away.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<McpProposalStatus>))]
public enum McpProposalStatus
{
    /// <summary>Saved by the tool; nothing was changed and nobody but the user has seen it.</summary>
    Pending,

    /// <summary>A person clicked "Použít" in the app and the service made the change, or sent the draft of a bulk e-mail from its form (D-126).</summary>
    Applied,

    /// <summary>A person clicked "Zahodit" in the app.</summary>
    Discarded
}
