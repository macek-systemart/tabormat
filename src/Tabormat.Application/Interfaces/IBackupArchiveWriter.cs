using Tabormat.Shared.Enums;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// Writes a whole backup of the instance as a ZIP (format <c>tabormat-backup</c> version 1): <c>manifest.json</c>, <c>database.dump</c>
/// (<c>pg_dump -Fc</c>, stored without compression), <c>uploads/**</c> (the tree of <c>FileStorage:BasePath</c>) and <c>secrets.json</c> with the effective
/// keys of the instance (from the file or the environment, <see cref="InstanceSecretsSource"/>). The database is dumped first, then the files are added.
/// The ZIP carries personal data of the children and the keys of the instance: only its owner gets it, never an AI client.
/// </summary>
public interface IBackupArchiveWriter
{
    /// <summary>
    /// Writes the backup to <paramref name="output"/> (asynchronously; a response stream of Kestrel allows nothing else). One backup at a time: while another
    /// one runs it throws <see cref="BackupInProgressException"/> before it writes anything.
    /// </summary>
    Task<BackupArchiveInfo> WriteAsync(Stream output, CancellationToken cancellationToken);
}

/// <summary>What was written: the bytes of the ZIP, the number of its entries and where the keys in it came from.</summary>
public sealed record BackupArchiveInfo(long Bytes, int FileCount, InstanceSecretsSource SecretsSource);

/// <summary>Another backup of the instance is being written; the caller answers 409 and nothing was written.</summary>
public sealed class BackupInProgressException() : InvalidOperationException("Jiná záloha se právě vytváří. Zkuste to za chvíli znovu.");
