namespace Tabormat.Application.Interfaces;

/// <summary>
/// The dumps the start made before it applied pending migrations (<c>&lt;DataPath&gt;/backups/pre-migration-*.dump</c>, <c>pg_dump -Fc</c>, the newest
/// <c>Backups:RetainBeforeMigrations</c> kept). The page of backups lists them and lets the owner download one.
/// </summary>
public interface IPreMigrationBackups
{
    /// <summary>The dumps there are, the newest first; an empty list when there is none or no folder.</summary>
    IReadOnlyList<PreMigrationBackupFile> List();

    /// <summary>
    /// Opens the dump <paramref name="fileName"/> for reading. Only a name that <see cref="List"/> returns opens: the name comes from a request, so anything
    /// else (another file, a path, <c>..</c>) is null, the same as a dump that is gone.
    /// </summary>
    Stream? OpenRead(string fileName);
}

/// <summary>One dump before migrations: its file name, when it was made (UTC), its size and the last migration of the database it holds (null when unknown).</summary>
public sealed record PreMigrationBackupFile(string FileName, DateTime CreatedAt, long SizeBytes, string? FromMigration);
