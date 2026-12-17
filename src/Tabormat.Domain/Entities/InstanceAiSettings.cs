namespace Tabormat.Domain.Entities;

/// <summary>
/// The choices of the owner of the instance about its AI assistant (MCP): whether AI applications may use the server at all, whether a proposal of an AI that has no warning is
/// applied at once and whether an AI reads every value of the data. One row (<see cref="SingleId"/>) for the whole instance, the parents included: the server decides first (<c>Mcp__Enabled</c>, never on the public demo),
/// these choices come on top of it. A missing row reads as the defaults (MCP on, proposals wait for a click, the sensitive values stay hidden). The tools turned off one by one are <see cref="McpToolSetting"/>.
/// </summary>
public class InstanceAiSettings
{
    /// <summary>The id of the one row; the database refuses any other.</summary>
    public const int SingleId = 1;

    public int Id { get; set; } = SingleId;

    /// <summary>Whether connected AI applications may use the server. Off keeps every grant: they work again once it is on.</summary>
    public bool McpEnabled { get; set; } = true;

    /// <summary>Whether a proposal of an AI that has no warning, deletes nothing and is no money, document or message is applied at once (off by default).</summary>
    public bool AutoApplyProposals { get; set; }

    /// <summary>When <see cref="AutoApplyProposals"/> was last switched; null while it never was.</summary>
    public DateTime? AutoApplyChangedAt { get; set; }

    /// <summary>Who switched <see cref="AutoApplyProposals"/> last; null when nobody did or the account is gone.</summary>
    public Guid? AutoApplyChangedByUserId { get; set; }

    public User? AutoApplyChangedBy { get; set; }

    /// <summary>
    /// Whether connected AI applications read every value: the birth number, the insurer, the health restrictions, the notes and reasons of the parent, the sensitive answers, the
    /// addresses, the masked requests and the contents of the files (off by default). For the whole instance, the AI application of a parent over his own applications included;
    /// the organizer carries the responsibility. It never widens whose data an application reads.
    /// </summary>
    public bool AllowSensitiveData { get; set; }

    public DateTime UpdatedAt { get; set; }
}
