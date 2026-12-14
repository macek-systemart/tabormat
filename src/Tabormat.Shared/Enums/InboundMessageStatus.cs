using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>State of a stored inbound message in the processing queue (D-093).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<InboundMessageStatus>))]
public enum InboundMessageStatus
{
    /// <summary>Stored and acknowledged to the sender; waits for the processor.</summary>
    Received,

    /// <summary>Claimed by the processor.</summary>
    Processing,

    /// <summary>Turned into an <c>InboundEmail</c>.</summary>
    Processed,

    /// <summary>The same message was already stored (the same bytes, or the same Message-ID and sender with both copies verified); the raw file is gone.</summary>
    Duplicate,

    /// <summary>Thrown away on purpose (our own notification coming back, a mail loop); the raw file is gone.</summary>
    Dropped,

    /// <summary>Processing failed for good; <c>LastError</c> names the category.</summary>
    Failed
}
