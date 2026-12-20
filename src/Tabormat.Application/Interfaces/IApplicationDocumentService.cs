using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Interfaces;

public interface IApplicationDocumentService
{
    Task<(UploadApplicationDocumentResponse? Response, string? Error, int StatusCode)> UploadDocumentAsync(
        Guid applicationId,
        Guid parentUserId,
        Guid requiredDocumentId,
        string fileName,
        Stream fileStream,
        long fileSizeBytes,
        bool isAdmin = false,
        DateTime? issuedOn = null,
        CancellationToken cancellationToken = default,
        Guid? draftProfileId = null,
        bool draftOnly = false);

    /// <summary>
    /// The organizer saves a file as the document of a required document in the name of the parent (D-098); with <paramref name="approve"/> the
    /// document is approved at once, with the e-mail to the parent. The admin is refused (D-050).
    /// </summary>
    Task<(UploadApplicationDocumentResponse? Response, string? Error, int StatusCode)> UploadOnBehalfAsync(
        Guid applicationId,
        Guid organizerUserId,
        Guid requiredDocumentId,
        string fileName,
        Stream fileStream,
        long fileSizeBytes,
        bool approve,
        bool isAdmin = false,
        DateTime? issuedOn = null,
        CancellationToken cancellationToken = default);

    /// <summary>The organizer removes a document he saved in the name of the parent, row and file, without an e-mail; 409 for a document of the parent.</summary>
    /// <summary>The documents of the parent's earlier applications he can use again for the required documents of the event (D-140): the same child, the same type, valid for the event.</summary>
    Task<(List<ReusableDocumentResponse>? Response, string? Error, int StatusCode)> GetReusableDocumentsAsync(
        Guid parentUserId,
        bool isAdmin,
        Guid campId,
        Guid? exceptApplicationId,
        string childFirstName,
        string childLastName,
        DateTime? childDateOfBirth,
        CancellationToken cancellationToken = default);

    /// <summary>The same for an application that exists: the event, the account and the child are the application's own (D-140).</summary>
    Task<(List<ReusableDocumentResponse>? Response, string? Error, int StatusCode)> GetReusableDocumentsForApplicationAsync(
        Guid applicationId,
        Guid parentUserId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    /// <summary>The parent uses a document of an earlier application again: its copy becomes a new document of the application, waiting for the review (D-140).</summary>
    Task<(UploadApplicationDocumentResponse? Response, string? Error, int StatusCode)> ReuseDocumentAsync(
        Guid applicationId,
        Guid parentUserId,
        Guid requiredDocumentId,
        Guid sourceDocumentId,
        bool isAdmin = false,
        CancellationToken cancellationToken = default,
        Guid? draftProfileId = null,
        bool draftOnly = false);

    Task<(string? Error, int StatusCode)> DeleteDocumentUploadedOnBehalfAsync(
        Guid applicationId,
        Guid documentId,
        Guid organizerUserId,
        bool isAdmin = false,
        CancellationToken cancellationToken = default);

    /// <summary>Removes a document of the parent's unsent draft, row and file (B-066); 409 once the application is submitted.</summary>
    Task<(string? Error, int StatusCode)> DeleteDraftDocumentAsync(
        Guid applicationId,
        Guid documentId,
        Guid parentUserId,
        bool isAdmin = false,
        CancellationToken cancellationToken = default);

    Task<(List<ApplicationDocumentListItemResponse>? Response, string? Error, int StatusCode)> GetDocumentsAsync(
        Guid applicationId,
        Guid userId,
        string userRole,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    /// <summary>The organizer fills in, corrects or removes the issue date of an uploaded document (D-138); changing it takes back an "accepted anyway".</summary>
    Task<(ApplicationDocumentListItemResponse? Response, string? Error, int StatusCode)> SetIssuedOnAsync(
        Guid applicationId,
        Guid documentId,
        Guid organizerUserId,
        DateTime? issuedOn,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The organizer records where the paper original of a document is (D-141): presented at the entry, given back after the event, or not presented (a tick taken back). The time is the
    /// clock of the server. Only for a document of a type that asks for the original, and not a rejected one; an original is given back only after it was presented.
    /// </summary>
    Task<(ApplicationDocumentListItemResponse? Response, string? Error, int StatusCode)> SetOriginalAsync(
        Guid applicationId,
        Guid documentId,
        Guid organizerUserId,
        DocumentOriginalState state,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    Task<(ReviewDocumentResponse? Response, string? Error, int StatusCode)> ReviewDocumentAsync(
        Guid applicationId,
        Guid documentId,
        Guid reviewerUserId,
        ReviewDocumentRequest request,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    Task<(byte[]? FileBytes, string? FileName, string? ContentType, string? Error, int StatusCode)> GetDocumentFileAsync(
        Guid applicationId,
        Guid documentId,
        Guid userId,
        string userRole,
        bool isAdmin,
        CancellationToken cancellationToken = default);
}
