namespace Tabormat.Shared.DTOs;

/// <summary>
/// The switches of the AI assistant of the instance: MCP for connected AI applications, the automatic use of proposals and the access to every value of the data. A switch left out (null) stays as the server has
/// it, so a page that shows an older state of one switch does not turn another back (every organizer of the instance shares the settings).
/// </summary>
public class UpdateMcpSettingsRequest
{
    /// <summary>Whether connected AI applications may use the server; null leaves it. Off keeps the connections; they work again once it is on.</summary>
    public bool? Enabled { get; set; }

    /// <summary>Whether a proposal of an AI without a warning is applied at once; null leaves it.</summary>
    public bool? AutoApplyProposals { get; set; }

    /// <summary>The owner read the warning about the automatic use of proposals: turning it on without it is refused (400).</summary>
    public bool ConfirmAutoApplyRisk { get; set; }

    /// <summary>The password of the account, given again: turning the automatic use of proposals on without it is refused (400). Nothing else asks for it.</summary>
    public string? Password { get; set; }

    /// <summary>Whether connected AI applications read every value (birth numbers, health data, sensitive answers, notes, addresses, files); null leaves it.</summary>
    public bool? AllowSensitiveData { get; set; }

    /// <summary>The organizer read that the responsibility for the data is his: turning the access to every value on without it is refused (400).</summary>
    public bool ConfirmSensitiveDataRisk { get; set; }
}
