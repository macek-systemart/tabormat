using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>Where the paper original of a document is (D-141): not presented yet, presented at the entry, or given back after the event.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DocumentOriginalState>))]
public enum DocumentOriginalState
{
    None,
    Presented,
    Returned,
}
