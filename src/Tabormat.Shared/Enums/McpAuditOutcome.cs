using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>How a call of a tool that writes ended (D-120): it was done, it failed, or it was refused before it ran.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<McpAuditOutcome>))]
public enum McpAuditOutcome
{
    /// <summary>The tool did what it was asked.</summary>
    Ok,

    /// <summary>The tool ran and failed (not found, a rule of the service, a validation): nothing was changed.</summary>
    Error,

    /// <summary>The call was refused before the tool ran (scope, role, a budget, the cap of a bulk action): nothing was changed.</summary>
    Rejected
}
