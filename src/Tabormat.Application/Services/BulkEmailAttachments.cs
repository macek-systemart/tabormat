using Tabormat.Application.Models;

namespace Tabormat.Application.Services;

/// <summary>
/// Přílohy hromadného e-mailu tábora (<c>POST api/camps/{campId}/participants/bulk-email</c>): limity počtu a velikosti
/// a převod na <see cref="EmailAttachment"/> s obsahem v Base64. Limity se kontrolují dřív, než se sáhne na tábor.
/// </summary>
public static class BulkEmailAttachments
{
    // 8 MB: headroom for the whole multipart request under a reverse proxy that limits request bodies to 10 MB (e.g. nginx with
    // client_max_body_size 10m; its default of 1m is too small for attachments).
    public const long MaxTotalSize = 8 * 1024 * 1024;
    public const int MaxCount = 10;

    /// <summary>Česká chyba pro 400, když je příloh víc než <see cref="MaxCount"/> nebo mají dohromady víc než <see cref="MaxTotalSize"/>; jinak null.</summary>
    public static string? Validate(IReadOnlyCollection<AttachmentUpload>? uploads)
    {
        if (uploads is not null && uploads.Count > MaxCount)
        {
            return $"Maximální počet příloh je {MaxCount}.";
        }

        if (uploads is not null && uploads.Sum(u => u.Length) > MaxTotalSize)
        {
            return "Celková velikost příloh nesmí překročit 8 MB.";
        }

        return null;
    }

    /// <summary>Načte přílohy do <see cref="EmailAttachment"/> (chybějící typ = <c>application/octet-stream</c>); bez příloh null.</summary>
    public static async Task<List<EmailAttachment>?> ToEmailAttachmentsAsync(
        IReadOnlyCollection<AttachmentUpload>? uploads,
        CancellationToken cancellationToken)
    {
        if (uploads is null || uploads.Count == 0)
        {
            return null;
        }

        var emailAttachments = new List<EmailAttachment>(uploads.Count);
        foreach (var upload in uploads)
        {
            using var ms = new MemoryStream();
            using (var content = upload.OpenReadStream())
            {
                await content.CopyToAsync(ms, cancellationToken);
            }

            emailAttachments.Add(new EmailAttachment
            {
                FileName = upload.FileName,
                ContentType = string.IsNullOrWhiteSpace(upload.ContentType) ? "application/octet-stream" : upload.ContentType,
                Base64Content = Convert.ToBase64String(ms.ToArray())
            });
        }

        return emailAttachments;
    }
}
