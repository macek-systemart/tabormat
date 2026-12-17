using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>
/// The AI assistant of the instance as its owner sets it on the page "AI asistent → Nástroje": whether the server offers MCP at all (<see cref="Configured"/>, decided by
/// the operator and never on the public demo), the switch of the owner, the automatic use of proposals, the access to every value and every tool of the server with its switch.
/// </summary>
public class McpSettingsResponse
{
    /// <summary>Whether the server offers MCP (<c>Mcp__Enabled</c>, never on the public demo); when not, the switch of the owner changes nothing.</summary>
    public bool Configured { get; set; }

    /// <summary>Why the server does not offer MCP (<see cref="McpNotConfiguredReasons"/>: <c>environment</c>, <c>demo</c>); null when it does.</summary>
    public string? NotConfiguredReason { get; set; }

    /// <summary>The switch of the owner: whether connected AI applications may use the server.</summary>
    public bool Enabled { get; set; }

    /// <summary>Whether an AI application can use the server now (<see cref="Configured"/> and <see cref="Enabled"/>).</summary>
    public bool Available { get; set; }

    /// <summary>Whether a proposal of an AI without a warning is applied at once (off by default).</summary>
    public bool AutoApplyProposals { get; set; }

    /// <summary>When the automatic use of proposals was last switched; null while it never was.</summary>
    public DateTime? AutoApplyChangedAt { get; set; }

    /// <summary>Whether connected AI applications read every value of the data, the sensitive ones and the files included (off by default).</summary>
    public bool AllowSensitiveData { get; set; }

    /// <summary>Every tool of the server, in the order of the groups of the page.</summary>
    public List<McpToolSettingResponse> Tools { get; set; } = [];
}

/// <summary>One tool of the MCP server on the page of the tools.</summary>
public class McpToolSettingResponse
{
    /// <summary>The name of the tool (<c>get_camp</c>), the key of the switch.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The tool in the words of the user (<c>Detail akce</c>).</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>The group of the page the tool is shown in (<c>Akce</c>, <c>Pošta</c>).</summary>
    public string Group { get; set; } = string.Empty;

    public McpToolAccess Access { get; set; }

    /// <summary>The roles whose AI applications may call it (organizer, parent or both).</summary>
    public List<UserRole> Roles { get; set; } = [];

    public bool Enabled { get; set; }

    /// <summary>The tool works only while <see cref="McpSettingsResponse.AllowSensitiveData"/> is on (<c>get_file_content</c>).</summary>
    public bool NeedsAllData { get; set; }
}
