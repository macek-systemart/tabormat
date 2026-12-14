using System.IO.Compression;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;

namespace Tabormat.Infrastructure.Backups;

/// <summary>
/// The whole backup as a ZIP (<see cref="IBackupArchiveWriter"/>): the database is dumped first to a temporary file in <c>&lt;DataPath&gt;/backups</c>
/// (a consistent snapshot), then the ZIP gets <c>database.dump</c> (stored, the dump is compressed already), the uploaded files, <c>secrets.json</c> with
/// the effective keys and <c>manifest.json</c>. A file deleted while the backup runs is missing from it, one added is there or not. The ZIP is written with
/// asynchronous writes only, so it can stream straight into a response of Kestrel; one backup at a time.
/// </summary>
public sealed class BackupArchiveWriter(
    IPostgresClientTools tools,
    IBackupDatabase database,
    BackupPaths paths,
    IAppVersion appVersion,
    IInstanceSecrets secrets,
    IConfiguration configuration,
    TimeProvider timeProvider,
    ILogger<BackupArchiveWriter> logger) : IBackupArchiveWriter
{
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);

    public async Task<BackupArchiveInfo> WriteAsync(Stream output, CancellationToken cancellationToken)
    {
        if (!await _oneAtATime.WaitAsync(0, cancellationToken))
        {
            throw new BackupInProgressException();
        }

        string? dumpPath = null;
        try
        {
            var createdAt = timeProvider.GetUtcNow().UtcDateTime;
            var connectionString = configuration.GetConnectionString("tabormatdb")
                                   ?? throw new InvalidOperationException("ConnectionStrings:tabormatdb is not configured.");
            var server = await database.ServerVersionAsync(connectionString, cancellationToken);
            var pgDump = await tools.DumpVersionAsync(cancellationToken);
            PostgresCompatibility.EnsureDumpable(server, pgDump);
            var lastMigration = await database.LastMigrationAsync(connectionString, cancellationToken);

            dumpPath = paths.NewTemporaryFile(".dump");
            await tools.DumpAsync(connectionString, dumpPath, cancellationToken);

            await using var counting = new AsyncOnlyOutput(output);
            var entries = 0;
            await using (var zip = await ZipArchive.CreateAsync(counting, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: null, cancellationToken))
            {
                await AddFileAsync(zip, BackupArchiveReader.DatabaseEntry, dumpPath, CompressionLevel.NoCompression, createdAt, cancellationToken);
                entries++;

                foreach (var (entryName, path) in UploadedFiles())
                {
                    if (await TryAddUploadAsync(zip, entryName, path, cancellationToken))
                    {
                        entries++;
                    }
                }

                var keys = new StoredSecrets { JwtSecret = secrets.JwtSecret, MailSecretsKey = secrets.MailSecretsKey };
                await AddTextAsync(zip, BackupArchiveReader.SecretsEntry, InstanceSecretsFile.Serialize(keys), createdAt, cancellationToken);
                entries++;

                // The manifest is the last entry, so it counts every entry, itself included.
                entries++;
                var manifest = new BackupManifest
                {
                    CreatedAt = createdAt,
                    AppVersion = appVersion.Version,
                    GitSha = appVersion.GitSha,
                    LastMigration = lastMigration,
                    PostgresServerVersion = server.Text,
                    PgDumpVersion = pgDump,
                    SecretsSource = secrets.Source,
                    FileCount = entries,
                };
                await AddTextAsync(zip, BackupManifest.EntryName, manifest.ToJson(), createdAt, cancellationToken);
            }

            await counting.FlushAsync(cancellationToken);

            logger.LogInformation("Backup of the instance written: {Entries} entries, {Bytes} bytes", entries, counting.BytesWritten);
            return new BackupArchiveInfo(counting.BytesWritten, entries, secrets.Source);
        }
        finally
        {
            if (dumpPath is not null)
            {
                BackupPaths.TryDelete(dumpPath);
            }

            _oneAtATime.Release();
        }
    }

    /// <summary>
    /// The files under the root of the uploads with their names in the ZIP. Links are not followed, and the data folder's own files (the keys, the token of
    /// the setup, the folder of the backups) are left out where the root holds them.
    /// </summary>
    private IEnumerable<(string EntryName, string Path)> UploadedFiles()
    {
        if (!Directory.Exists(paths.UploadsRoot))
        {
            yield break;
        }

        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
        foreach (var file in Directory.EnumerateFiles(paths.UploadsRoot, "*", options))
        {
            if (paths.IsOwnFile(file))
            {
                continue;
            }

            var relative = Path.GetRelativePath(paths.UploadsRoot, file).Replace(Path.DirectorySeparatorChar, '/');
            yield return (BackupArchiveReader.UploadsPrefix + relative, file);
        }
    }

    private async Task<bool> TryAddUploadAsync(ZipArchive zip, string entryName, string path, CancellationToken cancellationToken)
    {
        FileStream source;
        try
        {
            source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, useAsync: true);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // Deleted since the folder was listed: the backup is a snapshot of the moment, the file is no longer part of it.
            logger.LogInformation("An uploaded file was deleted while the backup ran and is not in it");
            return false;
        }

        await using (source)
        {
            var entry = zip.CreateEntry(entryName, CompressionLevel.Fastest);
            entry.LastWriteTime = File.GetLastWriteTimeUtc(path);
            await using var target = await entry.OpenAsync(cancellationToken);
            await source.CopyToAsync(target, cancellationToken);
        }

        return true;
    }

    private static async Task AddFileAsync(
        ZipArchive zip, string entryName, string path, CompressionLevel level, DateTime modified, CancellationToken cancellationToken)
    {
        var entry = zip.CreateEntry(entryName, level);
        entry.LastWriteTime = modified;
        await using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        await using var target = await entry.OpenAsync(cancellationToken);
        await source.CopyToAsync(target, cancellationToken);
    }

    private static async Task AddTextAsync(ZipArchive zip, string entryName, string text, DateTime modified, CancellationToken cancellationToken)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.Fastest);
        entry.LastWriteTime = modified;
        await using var target = await entry.OpenAsync(cancellationToken);
        await target.WriteAsync(Encoding.UTF8.GetBytes(text), cancellationToken);
    }

    /// <summary>
    /// The output of the ZIP, counting what is written to it. A response of Kestrel takes asynchronous writes only, but <see cref="ZipArchive"/> writes a
    /// few bytes synchronously on a stream that cannot seek (the data descriptor when an entry is closed, the end of a compressed entry): those are kept
    /// here and go out with the next asynchronous write or flush, so the output never sees a synchronous call.
    /// </summary>
    private sealed class AsyncOnlyOutput(Stream inner) : Stream
    {
        private readonly MemoryStream _pending = new();

        public long BytesWritten { get; private set; }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await SendPendingAsync(cancellationToken);
            await inner.WriteAsync(buffer, cancellationToken);
            BytesWritten += buffer.Length;
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async Task FlushAsync(CancellationToken cancellationToken)
        {
            await SendPendingAsync(cancellationToken);
            await inner.FlushAsync(cancellationToken);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            _pending.Write(buffer);
            BytesWritten += buffer.Length;
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void WriteByte(byte value) => Write([value]);

        // The pending bytes go out with the next asynchronous call; the writer flushes asynchronously at the end.
        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _pending.Dispose();
            }

            base.Dispose(disposing);
        }

        private async Task SendPendingAsync(CancellationToken cancellationToken)
        {
            if (_pending.Length == 0)
            {
                return;
            }

            await inner.WriteAsync(_pending.GetBuffer().AsMemory(0, (int)_pending.Length), cancellationToken);
            _pending.SetLength(0);
        }
    }
}
