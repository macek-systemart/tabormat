using Tabormat.Shared;

namespace Tabormat.Application.Settings;

/// <summary>
/// The check of a new version and the update of the instance (section <c>Updates</c>). No telemetry: the server alone downloads
/// <see cref="LatestJsonUrl"/> (no version, no identifier of the instance, no cookie) 5 minutes after the start and then every 12 hours, and the
/// browsers ask only the API for the answer. <see cref="UpdatesSettingsValidator"/> checks the section at start.
/// </summary>
public class UpdatesSettings
{
    public const string SectionName = "Updates";

    /// <summary>
    /// Whether the server checks for a new version (<c>Updates__CheckEnabled</c>). Unset = on outside the local environments
    /// (<see cref="StrictConfiguration"/>), off in Development, E2E and IntegrationTests; read it through <see cref="ChecksForUpdates"/>. A development build
    /// (<c>0.0.0-dev</c>) and a demo never check.
    /// </summary>
    public bool? CheckEnabled { get; set; }

    /// <summary>The file with the newest version (<c>Updates__LatestJsonUrl</c>, <c>{"version":"1.2.3",…}</c>); an absolute https address (http only locally).</summary>
    public string LatestJsonUrl { get; set; } = ProjectLinks.LatestJson;

    /// <summary>
    /// The deploy hook of the service on Render (<c>Updates__RenderDeployHookUrl</c>, <c>https://api.render.com/deploy/srv-…?key=…</c>), empty without
    /// one. A secret: only an environment variable sets it (never a form, the database or a backup) and it is never logged or answered.
    /// </summary>
    public string? RenderDeployHookUrl { get; set; }

    /// <summary>Whether the host of <paramref name="environmentName"/> checks for a new version: the setting, or the default of the environment.</summary>
    public bool ChecksForUpdates(string? environmentName) => CheckEnabled ?? StrictConfiguration.Applies(environmentName);
}
