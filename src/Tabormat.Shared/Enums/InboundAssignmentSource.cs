using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>How an inbound e-mail got its application or camp (D-093).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<InboundAssignmentSource>))]
public enum InboundAssignmentSource
{
    /// <summary>Not assigned to any application.</summary>
    None,

    /// <summary><c>In-Reply-To</c> / <c>References</c> point to an e-mail we sent about the application.</summary>
    Thread,

    /// <summary>The organizer assigned it.</summary>
    Manual
}
