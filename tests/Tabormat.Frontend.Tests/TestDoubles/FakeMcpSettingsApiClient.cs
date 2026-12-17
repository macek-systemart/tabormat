using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>
/// The settings of the AI assistant of the instance: <c>GET api/mcp/settings</c> answers <see cref="Settings"/>, the two PUTs record their request and answer the settings
/// with the change made (a switch left out stays, like on the server), or throw <see cref="SaveException"/> and leave them as they were.
/// </summary>
public sealed class FakeMcpSettingsApiClient : FakeTabormatApiClientBase
{
    public McpSettingsResponse Settings { get; set; } = Default();

    public Exception? GetException { get; set; }

    public Exception? SaveException { get; set; }

    public List<UpdateMcpSettingsRequest> SettingsSaves { get; } = [];

    public List<UpdateMcpToolsRequest> ToolSaves { get; } = [];

    public static McpToolSettingResponse Tool(string name, string title, string group, McpToolAccess access, bool enabled = true, params UserRole[] roles) => new()
    {
        Name = name,
        Title = title,
        Group = group,
        Access = access,
        Roles = roles.Length == 0 ? [UserRole.Organizer] : [.. roles],
        Enabled = enabled,
    };

    public static McpSettingsResponse Default() => new()
    {
        Configured = true,
        Enabled = true,
        Available = true,
        Tools =
        [
            Tool("get_current_user", "Přihlášený uživatel", "Účet a obecné", McpToolAccess.Read, true, UserRole.Organizer, UserRole.Parent),
            Tool("list_organizer_camps", "Moje akce", "Akce", McpToolAccess.Read),
            Tool("delete_camp", "Smazat akci", "Akce", McpToolAccess.Write),
            Tool("propose_event_change", "Navrhnout změnu akce", "Návrhy a koncepty", McpToolAccess.Propose),
            Tool("cancel_application", "Zrušit přihlášku", "Rodič", McpToolAccess.Write, true, UserRole.Parent),
        ],
    };

    public override Task<McpSettingsResponse> GetMcpSettingsAsync(CancellationToken cancellationToken = default) =>
        GetException is null ? Task.FromResult(Settings) : Task.FromException<McpSettingsResponse>(GetException);

    public override Task<McpSettingsResponse> UpdateMcpSettingsAsync(UpdateMcpSettingsRequest body, CancellationToken cancellationToken = default)
    {
        SettingsSaves.Add(body);
        if (SaveException is not null)
        {
            return Task.FromException<McpSettingsResponse>(SaveException);
        }

        Settings = Copy(Settings, tools: Settings.Tools);
        Settings.Enabled = body.Enabled ?? Settings.Enabled;
        Settings.Available = Settings.Configured && Settings.Enabled;
        if (body.AutoApplyProposals is { } autoApply && autoApply != Settings.AutoApplyProposals)
        {
            Settings.AutoApplyChangedAt = new DateTime(2026, 12, 12, 9, 0, 0, DateTimeKind.Utc);
            Settings.AutoApplyProposals = autoApply;
        }

        Settings.AllowSensitiveData = body.AllowSensitiveData ?? Settings.AllowSensitiveData;

        return Task.FromResult(Settings);
    }

    public override Task<McpSettingsResponse> UpdateMcpToolsAsync(UpdateMcpToolsRequest body, CancellationToken cancellationToken = default)
    {
        ToolSaves.Add(body);
        if (SaveException is not null)
        {
            return Task.FromException<McpSettingsResponse>(SaveException);
        }

        var switches = body.Tools.ToDictionary(tool => tool.Name, tool => tool.Enabled);
        Settings = Copy(Settings, [.. Settings.Tools.Select(tool => Tool(tool.Name, tool.Title, tool.Group, tool.Access, switches.GetValueOrDefault(tool.Name, tool.Enabled), [.. tool.Roles]))]);
        return Task.FromResult(Settings);
    }

    private static McpSettingsResponse Copy(McpSettingsResponse settings, List<McpToolSettingResponse> tools) => new()
    {
        Configured = settings.Configured,
        NotConfiguredReason = settings.NotConfiguredReason,
        Enabled = settings.Enabled,
        Available = settings.Available,
        AutoApplyProposals = settings.AutoApplyProposals,
        AutoApplyChangedAt = settings.AutoApplyChangedAt,
        AllowSensitiveData = settings.AllowSensitiveData,
        Tools = tools,
    };
}
