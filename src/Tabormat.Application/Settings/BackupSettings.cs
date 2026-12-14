namespace Tabormat.Application.Settings;

/// <summary>
/// The backups of the instance (section <c>Backups</c>): the dump of the database before the start applies pending migrations, the tools of PostgreSQL that
/// make and restore it, and the download of a whole backup by the owner. <see cref="BackupSettingsValidator"/> checks it at start.
/// </summary>
public class BackupSettings
{
    public const string SectionName = "Backups";

    public const int DefaultRetainBeforeMigrations = 5;
    public const int MinRetainBeforeMigrations = 1;
    public const int MaxRetainBeforeMigrations = 50;

    /// <summary>
    /// Whether the start dumps the database to <c>&lt;DataPath&gt;/backups/pre-migration-*.dump</c> before it applies pending migrations
    /// (<c>Backups__DumpBeforeMigrations</c>). Unset = on outside the local environments (<see cref="StrictConfiguration"/>), off in Development, E2E and
    /// IntegrationTests, where <c>pg_dump</c> is often missing; read it through <see cref="DumpsBeforeMigrations"/>.
    /// </summary>
    public bool? DumpBeforeMigrations { get; set; }

    /// <summary>How many dumps before migrations are kept, the newest ones (<c>Backups__RetainBeforeMigrations</c>, 1–50, default 5).</summary>
    public int RetainBeforeMigrations { get; set; } = DefaultRetainBeforeMigrations;

    /// <summary>The <c>pg_dump</c> the backups run (<c>Backups__PgDumpPath</c>; the name is looked up in <c>PATH</c>). Version 17 or newer than the server.</summary>
    public string PgDumpPath { get; set; } = "pg_dump";

    /// <summary>The <c>pg_restore</c> the restore runs (<c>Backups__PgRestorePath</c>).</summary>
    public string PgRestorePath { get; set; } = "pg_restore";

    /// <summary>Whether the owner may download a whole backup in the application (<c>Backups__DownloadEnabled</c>, default true; the demo turns it off).</summary>
    public bool DownloadEnabled { get; set; } = true;

    /// <summary>Whether the host of <paramref name="environmentName"/> dumps the database before migrations: the setting, or the default of the environment.</summary>
    public bool DumpsBeforeMigrations(string? environmentName) => DumpBeforeMigrations ?? StrictConfiguration.Applies(environmentName);
}
