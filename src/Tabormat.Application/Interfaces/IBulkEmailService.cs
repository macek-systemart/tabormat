using Tabormat.Application.Models;
using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

public interface IBulkEmailService
{
    Task<(BulkEmailResponse? Response, string? Error, int StatusCode)> BulkSendEmailAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        BulkEmailRequest request,
        List<EmailAttachment>? attachments = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// What one application would get of a text with variables (D-125): the subject and the text with the variables filled in, and the names that nobody fills in. Sends nothing and
    /// writes nothing.
    /// </summary>
    Task<(BulkEmailPreviewResponse? Response, string? Error, int StatusCode)> PreviewAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        BulkEmailPreviewRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The applications of the event among <paramref name="applicationIds"/> (the ones of other events are left out) as a person picks them for the preview, and how many e-mails they make: one per parent
    /// address. Read access to the event; sends and writes nothing (D-126).
    /// </summary>
    Task<(BulkEmailRecipientsResponse? Response, string? Error, int StatusCode)> ListRecipientsAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        IReadOnlyCollection<Guid> applicationIds,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// What the urge of a missing document would do (W1, D-142), with nothing sent: the applications that have no document of the type (all types when <paramref name="requiredDocumentId"/> is
    /// null), only a rejected one or an invalid one, how many e-mails it makes and what the first parent would read. Read access to the event.
    /// </summary>
    Task<(MissingDocumentsReminderPreviewResponse? Response, string? Error, int StatusCode)> PreviewMissingDocumentsReminderAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        Guid? requiredDocumentId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends the e-mail <c>document_missing_reminder</c> (the template of the event) to the parents of the applications of <see cref="PreviewMissingDocumentsReminderAsync"/>, each with the list of his
    /// own. The recipients are chosen by the server; the caller chooses only the document. With <paramref name="onlyApplicationIds"/> the e-mail goes only for those of them (the MCP tool sends what its
    /// preview showed, so an application that lacks a document since the preview is not mailed without having been shown); the caller never adds an application the server would not have chosen. Write access to the event.
    /// </summary>
    Task<(BulkEmailResponse? Response, string? Error, int StatusCode)> SendMissingDocumentsReminderAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        Guid? requiredDocumentId,
        IReadOnlyCollection<Guid>? onlyApplicationIds = null,
        CancellationToken cancellationToken = default);
}
