using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

/// <summary>The choices of the owner about the AI assistant of the instance: the one row of <see cref="InstanceAiSettings"/> and the tools switched by name (<see cref="McpToolSetting"/>).</summary>
public interface IMcpInstanceSettingsRepository
{
    /// <summary>The one row, or null when it is missing (it then reads as the defaults).</summary>
    Task<InstanceAiSettings?> GetSettingsAsync(CancellationToken cancellationToken = default);

    /// <summary>Every tool switched so far, the names of tools the server no longer has included.</summary>
    Task<List<McpToolSetting>> ListToolsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes the switches <paramref name="update"/> names into the one row (added with the defaults first when it is missing), and with
    /// <see cref="InstanceAiSettingsUpdate.ExpectedAutoApply"/> only while the automatic use is still that value. False when it is not: nothing was written.
    /// </summary>
    Task<bool> SaveSettingsAsync(InstanceAiSettingsUpdate update, CancellationToken cancellationToken = default);

    /// <summary>Switches the named tools, in one transaction; a tool switched before is overwritten.</summary>
    Task SaveToolsAsync(IReadOnlyCollection<(string Name, bool Enabled)> tools, Guid userId, DateTime now, CancellationToken cancellationToken = default);
}

/// <summary>
/// What a save of the settings of the AI assistant writes: <see cref="McpEnabled"/>, <see cref="AutoApplyProposals"/> (with who and when) and <see cref="AllowSensitiveData"/> only
/// when not null, and all of it only while the automatic use is <see cref="ExpectedAutoApply"/> when that is not null: the value the caller decided from (whether the password was needed).
/// </summary>
public sealed record InstanceAiSettingsUpdate(bool? McpEnabled, bool? ExpectedAutoApply, bool? AutoApplyProposals, bool? AllowSensitiveData, Guid UserId, DateTime Now);
