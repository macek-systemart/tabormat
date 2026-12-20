using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>The information for parents of an event (D-123): written by the organizer, read by the organizer and by the parents whose application is alive.</summary>
public interface ICampParentInfoService
{
    /// <summary>
    /// The information of the event: for its organizer and the admin always, for a parent only while the parent has a submitted application of the event that is new, waiting for completion
    /// or approved (a rejected and a cancelled one has none). Anybody else, and an event that does not exist, gets the same 404.
    /// </summary>
    Task<(CampParentInfoResponse? Response, string? Error, int StatusCode)> GetAsync(
        Guid campId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    /// <summary>Sets the information of the event (its organizer only): cleaned by <c>EmailHtml.Sanitize</c>, at most 50 000 characters before and after, an empty text removes it.</summary>
    Task<(CampParentInfoResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid campId, Guid userId, bool isAdmin, UpdateCampParentInfoRequest request, CancellationToken cancellationToken = default);

    Task<(CampParentInfoAttachmentResponse? Response, string? Error, int StatusCode)> UploadAttachmentAsync(
        Guid campId, Guid userId, bool isAdmin, string fileName, Stream content, CancellationToken cancellationToken = default);

    Task<(Stream? Content, string? FileName, string? ContentType, string? Error, int StatusCode)> DownloadAttachmentAsync(
        Guid campId, Guid attachmentId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    Task<(string? Error, int StatusCode)> DeleteAttachmentAsync(
        Guid campId, Guid attachmentId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);
}
