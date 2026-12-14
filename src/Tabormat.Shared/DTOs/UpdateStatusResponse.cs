using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>
/// The update of the instance (<c>GET api/system/update</c>, the organizer and the admin): whether the server checks for a new version
/// (<paramref name="CheckEnabled"/>: <c>Updates__CheckEnabled</c>, never on a development build or a demo), the running
/// <paramref name="CurrentVersion"/>, the newest release of <c>latest.json</c> from the last successful check (<paramref name="LatestVersion"/>,
/// <paramref name="CheckedAt"/> UTC, null before it) and whether it is newer (<paramref name="UpdateAvailable"/>), the notes of that release
/// (<paramref name="ReleaseNotesUrl"/>, an address of the project, never one of the file), where the instance runs (<paramref name="HostingTarget"/>) and
/// whether the owner can start the deploy hook of Render (<paramref name="DeployHookConfigured"/>; the address of the hook is a secret and never leaves the server).
/// </summary>
public sealed record UpdateStatusResponse(
    bool CheckEnabled,
    string CurrentVersion,
    string? LatestVersion,
    bool UpdateAvailable,
    DateTime? CheckedAt,
    string? ReleaseNotesUrl,
    HostingTarget HostingTarget,
    bool DeployHookConfigured);
