using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The page of backups of the owner of the instance (the account with the role Organizer; the admin never, D-050): what a backup will hold, the one-time links
/// to download one after the password is given again, and the audit of it. The ZIP itself writes <see cref="IBackupArchiveWriter"/>, the dumps before
/// updates keeps <see cref="IPreMigrationBackups"/>.
/// </summary>
public interface IBackupService
{
    /// <summary>The overview of the page; the admin gets 403.</summary>
    Task<(BackupOverviewResponse? Result, string? Error, int StatusCode)> GetOverviewAsync(
        Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    /// <summary>
    /// A one-time link to the whole backup or to a dump before an update. In this order: the admin 403, a switched-off download 403, an empty password 400,
    /// the password checked like a sign-in (locked 429, wrong 400 and an entry of the audit), a dump that is not there 404; then the link and its entry of the audit.
    /// </summary>
    Task<(BackupDownloadLinkResponse? Result, string? Error, int StatusCode)> CreateDownloadLinkAsync(
        Guid userId, bool isAdmin, CreateBackupDownloadLinkRequest request, string clientNetwork, CancellationToken cancellationToken = default);

    /// <summary>What a link opens, used up by this call; null for a link that is unknown, used or expired (and for any link while the download is off).</summary>
    BackupDownloadGrant? ConsumeDownloadLink(string token);

    /// <summary>Gives back a link this request used up but sent nothing for (another backup in progress): it opens again until its original expiry.</summary>
    void ReturnDownloadLink(string token);

    /// <summary>The entry of the audit for a download that ended: to the end (<paramref name="completed"/>) or broken off after <paramref name="bytes"/>.</summary>
    Task RecordDownloadAsync(BackupDownloadGrant grant, bool completed, long bytes, string clientNetwork, CancellationToken cancellationToken = default);
}

/// <summary>What a one-time link opens: the whole backup (<see cref="PreMigrationFile"/> null) or one dump before an update, for <see cref="UserId"/>.</summary>
public sealed record BackupDownloadGrant(Guid UserId, string? PreMigrationFile);
