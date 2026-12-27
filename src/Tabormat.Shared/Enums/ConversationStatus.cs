using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

[JsonConverter(typeof(JsonStringEnumConverter<ConversationStatus>))]
public enum ConversationStatus
{
    NeedsReply,
    WaitingForParent,
    Resolved
}
