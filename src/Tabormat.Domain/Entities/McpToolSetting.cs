namespace Tabormat.Domain.Entities;

/// <summary>
/// One tool of the MCP server switched by the owner of the instance, by its name. A tool without a row is on, so a tool a new version adds is on; the row of a tool the server no
/// longer has is ignored. A tool that is off is left out of the list of the tools and its call is refused with a sentence that says so.
/// </summary>
public class McpToolSetting
{
    /// <summary>The longest name of a tool the table holds.</summary>
    public const int ToolNameMaxLength = 64;

    /// <summary>The name of the tool (<c>get_camp</c>, <c>propose_event_change</c>).</summary>
    public string ToolName { get; set; } = string.Empty;

    public bool Enabled { get; set; }

    public DateTime UpdatedAt { get; set; }

    /// <summary>Who switched it last; null when the account is gone.</summary>
    public Guid? UpdatedByUserId { get; set; }

    public User? UpdatedBy { get; set; }
}
