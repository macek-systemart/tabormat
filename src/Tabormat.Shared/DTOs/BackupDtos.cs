using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>
/// The page of backups of the owner (<c>GET api/backups</c>): whether the whole backup may be downloaded, how big it will roughly be, where the keys of the
/// instance come from, the version of the server of PostgreSQL, the dumps the start made before updates and the latest actions of the audit of the instance.
/// </summary>
public class BackupOverviewResponse
{
    /// <summary>Whether the owner may download a backup here (<c>Backups__DownloadEnabled</c>; off on the public demo).</summary>
    public bool DownloadEnabled { get; set; }

    /// <summary>The size of the database on the server (<c>pg_database_size</c>; the dump in the backup is smaller).</summary>
    public long DatabaseBytes { get; set; }

    /// <summary>How many uploaded files the backup takes along, and their size.</summary>
    public int UploadedFileCount { get; set; }

    public long UploadedBytes { get; set; }

    /// <summary>Where the keys in the backup come from: the file of the instance, or variables of the environment the restored instance needs too.</summary>
    public InstanceSecretsSource SecretsSource { get; set; }

    /// <summary>The version of the server of PostgreSQL as it reports it (<c>17.2 …</c>).</summary>
    public string PostgresServerVersion { get; set; } = string.Empty;

    /// <summary>The server is newer than the tools of the backups (PostgreSQL 18 or newer): a download would fail, the page says why.</summary>
    public bool PostgresServerUnsupported { get; set; }

    /// <summary>The dumps before updates, the newest first.</summary>
    public List<PreMigrationBackupResponse> PreMigrationBackups { get; set; } = [];

    /// <summary>The latest actions of the audit of the instance, the newest first (at most <c>RecentActionCount</c>).</summary>
    public List<InstanceAuditEntryResponse> RecentActions { get; set; } = [];
}

/// <summary>A dump of the database the start made before it applied the migrations of an update.</summary>
public class PreMigrationBackupResponse
{
    public string FileName { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    public long SizeBytes { get; set; }

    /// <summary>The last migration of the database the dump holds; null when unknown.</summary>
    public string? FromMigration { get; set; }
}

/// <summary>One action of the audit of the instance: when, who, what (a code and its Czech label), a short detail and the network of the client.</summary>
public class InstanceAuditEntryResponse
{
    public DateTime CreatedAt { get; set; }

    /// <summary>Who acted: the sign-in e-mail of the account, or „smazaný účet“ once the account is deleted (<c>BackupService.DeletedAccountActor</c>).</summary>
    public string Actor { get; set; } = string.Empty;

    /// <summary>The code of the action (<c>backup.link</c>, <c>backup.downloaded</c>, …).</summary>
    public string Action { get; set; } = string.Empty;

    /// <summary>What happened, in Czech.</summary>
    public string Label { get; set; } = string.Empty;

    public string? Detail { get; set; }

    public string? ClientNetwork { get; set; }
}

/// <summary>
/// The password of the owner for a link to download a backup (<c>POST api/backups/download-link</c>): the whole backup, or the dump before an update named by
/// <see cref="PreMigrationFile"/>. The password is not required by the model on purpose: an empty one is the 400 of the service after the check of the role.
/// </summary>
public class CreateBackupDownloadLinkRequest
{
    public string? Password { get; set; }

    /// <summary>The file name of a dump before an update (<see cref="PreMigrationBackupResponse.FileName"/>); null for the whole backup.</summary>
    public string? PreMigrationFile { get; set; }
}

/// <summary>A one-time link to the download (the path on this server) and when it stops working.</summary>
public class BackupDownloadLinkResponse
{
    /// <summary>The path of the download (<c>/api/backups/download/{token}</c>); the browser opens it itself, once.</summary>
    public string Url { get; set; } = string.Empty;

    public DateTime ExpiresAt { get; set; }
}
