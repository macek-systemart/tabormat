using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// An attachment of an e-mail of the mailbox saved to an application of the organizer (D-098): as the file of a required document in the name
/// of the parent, or among the "Další soubory". Only the owner of the mailbox; the admin gets 403 as everywhere in the mailbox.
/// </summary>
public interface IInboxAttachmentSaveService
{
    /// <summary>
    /// Saves the attachment as the document of a required document of the application (the same checks as the parent's upload). The sender of the e-mail
    /// has to be the parent or a guardian of the application to approve the document at once (400 otherwise, and 400 when the verification of the sender
    /// failed); without approving, a different sender only gets a warning in the response.
    /// </summary>
    Task<(SaveInboxAttachmentAsDocumentResponse? Response, string? Error, int StatusCode)> SaveAsDocumentAsync(
        Guid organizerId,
        Guid userId,
        bool isAdmin,
        Guid emailId,
        Guid attachmentId,
        SaveInboxAttachmentAsDocumentRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether the attachment may be saved by an assistant (D-120, fourth correction round; D-121): the sender of the e-mail is the verified sender of the family, that is the message passed
    /// the check of the sender and its address is the e-mail of the parent's account of the application. The address of a guardian does not count, the parent wrote it. What
    /// the family sees in its files and documents is a thing a person puts there, so an attachment from anybody else is saved in the app. 400 with the sentence for the assistant when it
    /// may not; a missing e-mail, attachment or application is the 404 and the 403 of the save itself.
    /// </summary>
    Task<(string? Error, int StatusCode)> CheckFamilySenderAsync(
        Guid organizerId,
        Guid userId,
        bool isAdmin,
        Guid emailId,
        Guid attachmentId,
        Guid applicationId,
        CancellationToken cancellationToken = default);

    /// <summary>Saves the attachment among the "Další soubory" of the application (the parent sees it, the note only the organizer).</summary>
    Task<(ApplicationFileResponse? Response, string? Error, int StatusCode)> SaveAsFileAsync(
        Guid organizerId,
        Guid userId,
        bool isAdmin,
        Guid emailId,
        Guid attachmentId,
        SaveInboxAttachmentAsFileRequest request,
        CancellationToken cancellationToken = default);
}
