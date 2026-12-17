using Microsoft.Extensions.Options;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Shared;

namespace Tabormat.Api.Mcp;

/// <summary>
/// The MCP server of this instance at one moment. <see cref="Configured"/> is the decision of the server (<c>Mcp__Enabled</c>, and never on a demo), with
/// <see cref="NotConfiguredReason"/> (<see cref="McpNotConfiguredReasons"/>) when it is off; <see cref="EnabledByOwner"/>, <see cref="AutoApplyProposals"/>,
/// <see cref="AllowSensitiveData"/> and <see cref="DisabledTools"/> are the choices of the owner of the instance in the application.
/// </summary>
public sealed record McpInstanceSnapshot(
    bool Configured,
    string? NotConfiguredReason,
    bool EnabledByOwner,
    bool AutoApplyProposals,
    bool AllowSensitiveData,
    IReadOnlySet<string> DisabledTools)
{
    /// <summary>Whether an AI application can use the server now.</summary>
    public bool Available => Configured && EnabledByOwner;

    /// <summary>Whether the owner turned the tool off; a name the server does not have is never off.</summary>
    public bool IsToolDisabled(string tool) => DisabledTools.Contains(tool);
}

/// <summary>
/// Whether this instance offers the MCP server (singleton). The server side is fixed for the life of the process: off with <c>Mcp__Enabled=false</c> and
/// always off on the public demo, whatever <c>Mcp__Enabled</c> says. The choices of the owner (<see cref="InstanceAiSettings"/>, <see cref="McpToolSetting"/>) are read
/// from the database and kept for <see cref="Lifetime"/>: a save in this process forgets them at once (<see cref="Invalidate"/>), another instance of the API picks a
/// save up within that time. A missing row is the defaults: on, proposals wait for a click, the sensitive values hidden, every tool on.
/// </summary>
public sealed class McpInstanceState(IOptions<McpSettings> settings, IDemoMode demo, IServiceScopeFactory scopes, TimeProvider time)
{
    /// <summary>How long the choices of the owner are kept before they are read again.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(15);

    private readonly string? _notConfiguredReason = demo.IsEnabled ? McpNotConfiguredReasons.Demo
        : !settings.Value.Enabled ? McpNotConfiguredReasons.Environment
        : null;

    private sealed record Kept(McpInstanceSnapshot Snapshot, DateTimeOffset Until, long Generation);

    private Kept? _kept;
    private long _generation;

    public async ValueTask<McpInstanceSnapshot> GetAsync(CancellationToken cancellationToken = default)
    {
        var generation = Interlocked.Read(ref _generation);
        if (Volatile.Read(ref _kept) is { } kept && kept.Generation == generation && time.GetUtcNow() < kept.Until)
        {
            return kept.Snapshot;
        }

        var snapshot = await ReadAsync(cancellationToken);
        // A save that forgot the kept state while this read was running may have come after the read: the answer is given, but not kept.
        if (Interlocked.Read(ref _generation) == generation)
        {
            Volatile.Write(ref _kept, new Kept(snapshot, time.GetUtcNow() + Lifetime, generation));
        }

        return snapshot;
    }

    /// <summary>Forgets the kept choices of the owner, so the next <see cref="GetAsync"/> reads the database (after a save).</summary>
    public void Invalidate() => Interlocked.Increment(ref _generation);

    private async Task<McpInstanceSnapshot> ReadAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IMcpInstanceSettingsRepository>();
        var row = await repository.GetSettingsAsync(cancellationToken) ?? new InstanceAiSettings();
        var tools = await repository.ListToolsAsync(cancellationToken);
        return new McpInstanceSnapshot(
            Configured: _notConfiguredReason is null,
            NotConfiguredReason: _notConfiguredReason,
            EnabledByOwner: row.McpEnabled,
            AutoApplyProposals: row.AutoApplyProposals,
            AllowSensitiveData: row.AllowSensitiveData,
            DisabledTools: tools.Where(tool => !tool.Enabled).Select(tool => tool.ToolName).ToHashSet(StringComparer.Ordinal));
    }
}
