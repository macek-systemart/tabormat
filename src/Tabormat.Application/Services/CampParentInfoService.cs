using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="ICampParentInfoService"/>
public class CampParentInfoService(ICampRepository camps, IApplicationRepository applications, IFileStorageService storage, TimeProvider time, TeamAccess? team = null) : ICampParentInfoService
{
    public const string CampNotFound = "Akce nenalezena.";

    public const string TooLongError = "Informace pro rodiče jsou příliš dlouhé (nejvýše 50 000 znaků).";

    private const string AttachmentNotFound = "Příloha nenalezena.";

    // The detail uses this for the tab, the list and each download independently enforce it again.
    internal static async Task<bool> CanReadAsync(Camp camp, Caller caller, IApplicationRepository applications, CancellationToken cancellationToken) =>
        camp.DeletedAt is null && (!ResourceAccess.ForCampWork(camp, caller, AccessIntent.Read).IsDenied
            || await applications.ExistsLiveSubmittedForParentAsync(camp.Id, caller.UserId, cancellationToken));

    private async Task<(Camp? Camp, AccessCheck Access)> ForWriteAsync(Guid campId, Caller caller, CancellationToken cancellationToken)
    {
        var camp = await camps.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, AccessCheck.NotFound(CampNotFound));
        }

        var access = ResourceAccess.ForCampWork(camp, caller, AccessIntent.Write);
        return (access.IsDenied ? null : camp, access);
    }

    public async Task<(CampParentInfoResponse? Response, string? Error, int StatusCode)> GetAsync(
        Guid campId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var camp = await camps.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null || !await CanReadAsync(camp, new Caller(userId, isAdmin, team), applications, cancellationToken))
        {
            return (null, CampNotFound, 404);
        }

        return (await MapAsync(camp, new Caller(userId, isAdmin, team), cancellationToken), null, 200);
    }

    public async Task<(CampParentInfoResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid campId, Guid userId, bool isAdmin, UpdateCampParentInfoRequest request, CancellationToken cancellationToken = default)
    {
        var (camp, access) = await ForWriteAsync(campId, new Caller(userId, isAdmin, team), cancellationToken);
        if (camp is null)
        {
            return (null, access.Error, access.StatusCode);
        }

        var (html, error) = Clean(request.Html);
        if (error is not null)
        {
            return (null, error, 400);
        }

        camp.ParentInfoHtml = html;
        camp.UpdatedAt = time.GetUtcNow().UtcDateTime;
        await camps.SaveChangesAsync(cancellationToken);
        return (await MapAsync(camp, new Caller(userId, isAdmin, team), cancellationToken), null, 200);
    }

    public async Task<(CampParentInfoAttachmentResponse? Response, string? Error, int StatusCode)> UploadAttachmentAsync(
        Guid campId, Guid userId, bool isAdmin, string fileName, Stream content, CancellationToken cancellationToken = default)
    {
        var (camp, access) = await ForWriteAsync(campId, new Caller(userId, isAdmin, team), cancellationToken);
        if (camp is null)
        {
            return (null, access.Error, access.StatusCode);
        }

        // The form stream is seekable and bounded by the actual bytes of its multipart section, not the browser's declared size or type.
        if (content.Length == 0)
        {
            return (null, "Soubor je prázdný.", 400);
        }
        if (content.Length > CampParentInfo.MaxAttachmentSizeBytes)
        {
            return (null, $"Příloha může mít nejvýše {CampParentInfo.MaxAttachmentSizeMB} MB.", 400);
        }

        var name = InboundFileNames.Sanitize(fileName, 1, null);
        var extension = Path.GetExtension(name);
        if (!DocumentFileTypes.IsSupported(extension))
        {
            return (null, "Vyberte soubor ve formátu PDF, JPEG nebo PNG.", 400);
        }
        if (!await DocumentFileTypes.HasMatchingSignatureAsync(content, extension, cancellationToken))
        {
            return (null, "Obsah souboru neodpovídá jeho příponě.", 400);
        }

        var attachment = new CampParentInfoAttachment
        {
            Id = Guid.NewGuid(), CampId = campId, FileName = name, Size = content.Length, CreatedAt = time.GetUtcNow().UtcDateTime,
            StoragePath = await storage.SaveParentInfoAttachmentAsync(campId, content, cancellationToken)
        };
        try
        {
            camps.AddParentInfoAttachment(attachment);
            await camps.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            await storage.DeleteFileAsync(attachment.StoragePath, CancellationToken.None);
            throw;
        }

        return (MapAttachment(attachment), null, 201);
    }

    public async Task<(Stream? Content, string? FileName, string? ContentType, string? Error, int StatusCode)> DownloadAttachmentAsync(
        Guid campId, Guid attachmentId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var camp = await camps.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null || !await CanReadAsync(camp, new Caller(userId, isAdmin, team), applications, cancellationToken))
        {
            return (null, null, null, CampNotFound, 404);
        }

        var attachment = await camps.GetParentInfoAttachmentAsync(campId, attachmentId, cancellationToken);
        if (attachment is null)
        {
            return (null, null, null, AttachmentNotFound, 404);
        }

        var (content, error, status) = await storage.OpenFileAsync(attachment.StoragePath, cancellationToken);
        return content is null
            ? (null, null, null, error, status)
            : (content, attachment.FileName, DocumentFileTypes.ContentTypeOf(Path.GetExtension(attachment.FileName)), null, 200);
    }

    public async Task<(string? Error, int StatusCode)> DeleteAttachmentAsync(
        Guid campId, Guid attachmentId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var (camp, access) = await ForWriteAsync(campId, new Caller(userId, isAdmin, team), cancellationToken);
        if (camp is null)
        {
            return (access.Error, access.StatusCode);
        }

        var attachment = await camps.GetParentInfoAttachmentAsync(campId, attachmentId, cancellationToken);
        if (attachment is null)
        {
            return (AttachmentNotFound, 404);
        }

        camps.RemoveParentInfoAttachment(attachment);
        await camps.SaveChangesAsync(cancellationToken);
        await storage.DeleteFileAsync(attachment.StoragePath, CancellationToken.None);
        return (null, 204);
    }

    /// <summary>
    /// The text the way it is stored: at most the limit before and after <see cref="EmailHtml.Sanitize"/> (the cleaning may only shorten a text the editor wrote, but a text of another
    /// writer is held to the same limit both ways), and null where nothing visible is left (an empty text and a text of white space alone).
    /// </summary>
    public static (string? Html, string? Error) Clean(string? html)
    {
        if (html is { Length: > CampParentInfo.MaxLength })
        {
            return (null, TooLongError);
        }

        var cleaned = EmailHtml.Sanitize(html);
        if (cleaned.Length > CampParentInfo.MaxLength)
        {
            return (null, TooLongError);
        }

        return (HasVisibleContent(cleaned) ? cleaned : null, null);
    }

    /// <summary>True when the cleaned HTML shows something: a character that is not white space outside of tags, or an image. The empty paragraph an editor leaves after a text is cleared shows nothing.</summary>
    private static bool HasVisibleContent(string html)
    {
        var inTag = false;
        for (var i = 0; i < html.Length; i++)
        {
            var ch = html[i];
            if (inTag)
            {
                inTag = ch != '>';
            }
            else if (ch == '<')
            {
                if (string.Compare(html, i, "<img", 0, 4, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    return true;
                }

                inTag = true;
            }
            else if (!char.IsWhiteSpace(ch) && ch != ' ')
            {
                if (ch == '&' && string.Compare(html, i, "&nbsp;", 0, 6, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    i += 5;
                    continue;
                }

                return true;
            }
        }

        return false;
    }

    private static CampParentInfoAttachmentResponse MapAttachment(CampParentInfoAttachment attachment) => new()
    {
        Id = attachment.Id, FileName = attachment.FileName, Size = attachment.Size
    };

    private async Task<CampParentInfoResponse> MapAsync(Camp camp, Caller caller, CancellationToken cancellationToken) => new()
    {
        CampId = camp.Id,
        CanEdit = !ResourceAccess.ForCampWork(camp, caller, AccessIntent.Write).IsDenied,
        Attachments = (await camps.GetParentInfoAttachmentsAsync(camp.Id, cancellationToken)).Select(MapAttachment).ToList(),
        CampName = camp.Name,
        // Cleaned again where it is given out (D-123): what a row holds is never trusted to have been cleaned.
        Html = Clean(camp.ParentInfoHtml) is { Error: null } cleaned ? cleaned.Html : null,
    };
}
