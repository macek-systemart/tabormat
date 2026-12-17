using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Tabormat.Application.Authorization;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;

namespace Tabormat.Infrastructure.Backups;

/// <summary>
/// The page of backups of the owner (<see cref="IBackupService"/>). Every answer refuses the admin first (D-050: he never acts for the organization, and a
/// backup holds all of its data). The link is given only after the password is checked like a sign-in, and the audit of the instance records the link,
/// the wrong password and the end of every download. The overview names who did each action of the audit by the sign-in e-mail of the account, which only
/// the organizers of the instance see here.
/// </summary>
public sealed class BackupService(
    TabormatDbContext db,
    IOptions<BackupSettings> settings,
    IDemoMode demo,
    IPasswordConfirmationService passwordConfirmation,
    IInstanceAuditService audit,
    IPreMigrationBackups preMigrationBackups,
    IBackupDatabase database,
    BackupPaths paths,
    IInstanceSecrets secrets,
    IConfiguration configuration,
    BackupDownloadTokenStore links) : IBackupService
{
    /// <summary>The major version of PostgreSQL the tools of the image (<c>pg_dump</c> 17) dump; a newer server cannot be backed up by them.</summary>
    public const int SupportedPostgresMajor = 17;

    public const int RecentActionCount = 20;

    public const string DownloadDisabledError = "Stažení zálohy je na této instanci vypnuté.";
    public const string PasswordRequiredError = "Zadejte heslo.";
    public const string WrongPasswordError = "Heslo je nesprávné.";
    public const string PreMigrationBackupNotFoundError = "Záloha před aktualizací už neexistuje.";

    /// <summary>Who acted, in the audit, when the account is deleted: anonymized (its made-up address is not shown) or gone (the entry kept no user).</summary>
    public const string DeletedAccountActor = "smazaný účet";

    private static readonly CultureInfo Czech = CultureInfo.GetCultureInfo("cs-CZ");

    private bool DownloadEnabled => settings.Value.DownloadEnabled && !demo.IsEnabled;

    public async Task<(BackupOverviewResponse? Result, string? Error, int StatusCode)> GetOverviewAsync(
        Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        if (isAdmin)
        {
            return (null, ResourceAccess.AdminCannotAct, 403);
        }

        var connectionString = configuration.GetConnectionString("tabormatdb")
                               ?? throw new InvalidOperationException("ConnectionStrings:tabormatdb is not configured.");
        var server = await database.ServerVersionAsync(connectionString, cancellationToken);
        var databaseBytes = await database.SizeBytesAsync(connectionString, cancellationToken);
        var (fileCount, fileBytes) = UploadedFiles();
        var recent = await db.InstanceAuditEntries.AsNoTracking()
            .OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id)
            .Take(RecentActionCount)
            .Select(e => new
            {
                e.CreatedAt,
                e.Action,
                e.Detail,
                e.ClientNetwork,
                ActorEmail = e.User != null && e.User.DeletedAt == null ? e.User.Email : null,
            })
            .ToListAsync(cancellationToken);

        return (new BackupOverviewResponse
        {
            DownloadEnabled = DownloadEnabled,
            DatabaseBytes = databaseBytes,
            UploadedFileCount = fileCount,
            UploadedBytes = fileBytes,
            SecretsSource = secrets.Source,
            PostgresServerVersion = server.Text,
            PostgresServerUnsupported = server.Major > SupportedPostgresMajor,
            PreMigrationBackups =
            [
                .. preMigrationBackups.List().Select(f => new PreMigrationBackupResponse
                {
                    FileName = f.FileName,
                    CreatedAt = f.CreatedAt,
                    SizeBytes = f.SizeBytes,
                    FromMigration = f.FromMigration,
                }),
            ],
            RecentActions =
            [
                .. recent.Select(e => new InstanceAuditEntryResponse
                {
                    CreatedAt = e.CreatedAt,
                    Actor = e.ActorEmail ?? DeletedAccountActor,
                    Action = e.Action,
                    Label = Label(e.Action),
                    Detail = e.Detail,
                    ClientNetwork = e.ClientNetwork,
                }),
            ],
        }, null, 200);
    }

    public async Task<(BackupDownloadLinkResponse? Result, string? Error, int StatusCode)> CreateDownloadLinkAsync(
        Guid userId, bool isAdmin, CreateBackupDownloadLinkRequest request, string clientNetwork, CancellationToken cancellationToken = default)
    {
        if (isAdmin)
        {
            return (null, ResourceAccess.AdminCannotAct, 403);
        }

        if (!DownloadEnabled)
        {
            return (null, DownloadDisabledError, 403);
        }

        if (string.IsNullOrEmpty(request.Password))
        {
            return (null, PasswordRequiredError, 400);
        }

        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.DeletedAt == null, cancellationToken);
        if (user is null)
        {
            return (null, "Účet nebyl nalezen.", 404);
        }

        switch (await passwordConfirmation.ConfirmAsync(user, request.Password, clientNetwork, cancellationToken))
        {
            case PasswordConfirmationResult.Locked:
                return (null, PasswordConfirmationService.LockedMessage, 429);
            case PasswordConfirmationResult.Wrong:
                await audit.RecordAsync(InstanceAuditActions.BackupWrongPassword, userId, null, clientNetwork, cancellationToken);
                return (null, WrongPasswordError, 400);
        }

        var file = string.IsNullOrWhiteSpace(request.PreMigrationFile) ? null : request.PreMigrationFile;
        if (file is not null && preMigrationBackups.List().All(f => f.FileName != file))
        {
            return (null, PreMigrationBackupNotFoundError, 404);
        }

        var grant = new BackupDownloadGrant(userId, file);
        var (token, expiresAt) = links.Issue(grant);
        await audit.RecordAsync(InstanceAuditActions.BackupLink, userId, What(grant), clientNetwork, cancellationToken);
        return (new BackupDownloadLinkResponse { Url = DownloadPath + token, ExpiresAt = expiresAt }, null, 200);
    }

    /// <summary>The path a link starts with; the token follows (<c>RequestPathRedaction</c> hides it in every log).</summary>
    public const string DownloadPath = "/api/backups/download/";

    public BackupDownloadGrant? ConsumeDownloadLink(string token) => DownloadEnabled ? links.Consume(token) : null;

    public void ReturnDownloadLink(string token) => links.Return(token);

    public Task RecordDownloadAsync(BackupDownloadGrant grant, bool completed, long bytes, string clientNetwork, CancellationToken cancellationToken = default) =>
        audit.RecordAsync(
            completed ? InstanceAuditActions.BackupDownloaded : InstanceAuditActions.BackupAborted,
            grant.UserId,
            completed ? $"{What(grant)}, {Size(bytes)}" : $"{What(grant)}, přerušeno po {Size(bytes)}",
            clientNetwork,
            cancellationToken);

    /// <summary>The Czech label of an action of the audit of the instance.</summary>
    public static string Label(string action) => action switch
    {
        InstanceAuditActions.BackupLink => "Odkaz ke stažení zálohy",
        InstanceAuditActions.BackupDownloaded => "Záloha stažena",
        InstanceAuditActions.BackupAborted => "Stahování zálohy přerušeno",
        InstanceAuditActions.BackupWrongPassword => "Špatné heslo u zálohy",
        InstanceAuditActions.UpdateDeployHook => "Spuštěna aktualizace",
        InstanceAuditActions.AiAutoApplyOn => "Zapnuto automatické použití návrhů AI",
        InstanceAuditActions.AiAutoApplyOff => "Vypnuto automatické použití návrhů AI",
        InstanceAuditActions.AiAutoApplyWrongPassword => "Špatné heslo u návrhů AI",
        InstanceAuditActions.AiSensitiveDataOn => "Povolen AI přístup ke všem údajům",
        InstanceAuditActions.AiSensitiveDataOff => "Vypnut AI přístup ke všem údajům",
        InstanceAuditActions.ApiKeyCreated => "Založen klíč API",
        InstanceAuditActions.ApiKeyRevoked => "Odvolán klíč API",
        InstanceAuditActions.ApiKeyWrongPassword => "Špatné heslo u klíče API",
        _ => action,
    };

    private static string What(BackupDownloadGrant grant) =>
        grant.PreMigrationFile is { } file ? $"Záloha před aktualizací {file}" : "Celá záloha";

    private static string Size(long bytes) => string.Format(Czech, "{0:N0} B", bytes);

    // The files the ZIP takes along (BackupArchiveWriter): the tree of the uploads without links, and without the own files of the data folder where it holds them.
    private (int Count, long Bytes) UploadedFiles()
    {
        if (!Directory.Exists(paths.UploadsRoot))
        {
            return (0, 0);
        }

        var count = 0;
        long bytes = 0;
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
        foreach (var file in new DirectoryInfo(paths.UploadsRoot).EnumerateFiles("*", options))
        {
            if (paths.IsOwnFile(file.FullName))
            {
                continue;
            }

            count++;
            bytes += file.Length;
        }

        return (count, bytes);
    }
}
