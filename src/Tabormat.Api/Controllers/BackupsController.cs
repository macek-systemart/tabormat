using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Net.Http.Headers;
using Tabormat.Api.Demo;
using Tabormat.Api.OAuth;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.Controllers;

/// <summary>
/// The page of backups of the owner of the instance: the overview, a one-time link after the password is given again, and the download the browser opens
/// with that link. A backup holds the personal data of the children and the keys of the instance: the admin never gets one (the service refuses him first),
/// an AI client never (no tool), the public demo never (<see cref="DemoBlockedAttribute"/>).
/// </summary>
[ApiController]
[Route("api/backups")]
[Authorize(Policy = PolicyNames.RequireOrganizer)]
[DemoBlocked(DemoMessage)]
public class BackupsController(
    IBackupService backups,
    IBackupArchiveWriter archiveWriter,
    IPreMigrationBackups preMigrationBackups,
    ICurrentUserService currentUser,
    TimeProvider time,
    ILogger<BackupsController> logger) : ControllerBase
{
    public const string DemoMessage = "V ukázce se zálohy nestahují. Data se každou noc mažou.";

    public const string LinkNotFoundError = "Odkaz ke stažení zálohy neexistuje, už byl použitý, nebo vypršel. Vyžádejte si nový.";

    /// <summary>What a backup will hold, the dumps before updates and the latest actions of the audit of the instance. The admin gets 403.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(BackupOverviewResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetBackupOverview(CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
            return Forbid();

        var (result, error, statusCode) = await backups.GetOverviewAsync(userId, currentUser.IsAdmin, cancellationToken);
        return result is null ? this.ServiceError(error, statusCode) : Ok(result);
    }

    /// <summary>
    /// A one-time link (5 minutes) to the whole backup or to one dump before an update, after the password of the account. The admin 403, a switched-off
    /// download 403, an empty or wrong password 400 (a wrong one is recorded in the audit), too many wrong passwords 429, a dump that is gone 404.
    /// </summary>
    [HttpPost("download-link")]
    [EnableRateLimiting("password-check")]
    [ProducesResponseType(typeof(BackupDownloadLinkResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> CreateBackupDownloadLink([FromBody] CreateBackupDownloadLinkRequest request, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
            return Forbid();

        var clientNetwork = ClientNetwork.PartitionKey(HttpContext.Connection.RemoteIpAddress);
        var (result, error, statusCode) = await backups.CreateDownloadLinkAsync(userId, currentUser.IsAdmin, request, clientNetwork, cancellationToken);
        return result is null ? this.ServiceError(error, statusCode) : Ok(result);
    }

    /// <summary>
    /// The download itself, opened by the browser of the owner with the link (anonymous on purpose: the SPA signs in with a bearer token a navigation does
    /// not carry; the token of 256 random bits is the credential). Every bad link is the same 404, another backup in progress 409 before a byte is sent (the
    /// link is given back, not used up, and the audit records no download). The ZIP streams as it is written; the end of the download (to the end or broken
    /// off, with its size) goes to the audit. Not part of the API contract, and the token never reaches a log (<c>RequestPathRedaction</c>).
    /// </summary>
    [HttpGet("download/{token}")]
    [AllowAnonymous]
    [EnableRateLimiting(OAuthRateLimits.Link)]
    [ApiExplorerSettings(IgnoreApi = true)]
    public async Task<IActionResult> DownloadBackup(string token)
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers.Pragma = "no-cache";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers.XContentTypeOptions = "nosniff";

        if (backups.ConsumeDownloadLink(token) is not { } grant)
            return NotFound(new { error = LinkNotFoundError });

        var clientNetwork = ClientNetwork.PartitionKey(HttpContext.Connection.RemoteIpAddress);
        AttachmentBody? body = null;
        var completed = false;
        var nothingSent = false;
        try
        {
            if (grant.PreMigrationFile is { } fileName)
            {
                await using var dump = preMigrationBackups.OpenRead(fileName);
                if (dump is null)
                    return NotFound(new { error = LinkNotFoundError });

                body = new AttachmentBody(Response, "application/octet-stream", fileName, dump.CanSeek ? dump.Length : null);
                await dump.CopyToAsync(body, HttpContext.RequestAborted);
            }
            else
            {
                body = new AttachmentBody(Response, "application/zip", ArchiveFileName(time.GetUtcNow().UtcDateTime), contentLength: null);
                await archiveWriter.WriteAsync(body, HttpContext.RequestAborted);
            }

            await body.EnsureStartedAsync(HttpContext.RequestAborted);
            completed = true;
            return new EmptyResult();
        }
        catch (BackupInProgressException ex) when (!Response.HasStarted)
        {
            // Not a byte went out: the owner opens the same link once the other backup ended, and there is no download to record.
            backups.ReturnDownloadLink(token);
            nothingSent = true;
            return Conflict(new { error = ex.Message });
        }
        catch (Exception) when (HttpContext.RequestAborted.IsCancellationRequested)
        {
            // The browser broke the download off (closed, cancelled): nobody reads an answer any more.
            return new EmptyResult();
        }
        finally
        {
            if (!nothingSent)
            {
                await RecordAsync(grant, completed, body?.BytesWritten ?? 0, clientNetwork);
            }
        }
    }

    /// <summary>The name the browser saves the whole backup under: <c>tabormat-zaloha-20261212-101500.zip</c> (UTC).</summary>
    public static string ArchiveFileName(DateTime utcNow) => $"tabormat-zaloha-{utcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.zip";

    // The audit of the end of a download: never with the token of the request (it is cancelled after a break) and never failing the answer.
    private async Task RecordAsync(BackupDownloadGrant grant, bool completed, long bytes, string clientNetwork)
    {
        try
        {
            await backups.RecordDownloadAsync(grant, completed, bytes, clientNetwork, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning("The end of a download of a backup could not be recorded in the audit ({ExceptionType})", ex.GetType().Name);
        }
    }

    /// <summary>
    /// The body of the response of a download: it counts the bytes and sets the headers of an attachment only with the first one. An error before that is an
    /// ordinary answer <c>{ "error": "…" }</c> (a 409, the 500 of the exception handler), never a file of JSON the browser saves as the backup.
    /// </summary>
    private sealed class AttachmentBody(HttpResponse response, string contentType, string fileName, long? contentLength) : Stream
    {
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

        public async Task EnsureStartedAsync(CancellationToken cancellationToken)
        {
            if (!response.HasStarted)
            {
                Start();
                await response.StartAsync(cancellationToken);
            }
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (!response.HasStarted)
            {
                Start();
            }

            await response.Body.WriteAsync(buffer, cancellationToken);
            BytesWritten += buffer.Length;
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override Task FlushAsync(CancellationToken cancellationToken) =>
            response.HasStarted ? response.Body.FlushAsync(cancellationToken) : Task.CompletedTask;

        // Kestrel allows no synchronous IO, and nothing here needs it.
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        private void Start()
        {
            response.StatusCode = StatusCodes.Status200OK;
            response.ContentType = contentType;
            response.ContentLength = contentLength;
            response.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment") { FileName = fileName }.ToString();
        }
    }
}
