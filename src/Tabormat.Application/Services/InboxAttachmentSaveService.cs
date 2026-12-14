using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IInboxAttachmentSaveService"/>
public class InboxAttachmentSaveService : IInboxAttachmentSaveService
{
    public const string SenderMismatchApproveError =
        "Adresa odesílatele není e-mail rodiče této přihlášky, dokument nelze rovnou schválit. Uložte ho a zkontrolujte ho jako obvykle.";

    public const string SenderNotVerifiedApproveError =
        "Ověření odesílatele zprávy selhalo, dokument nelze rovnou schválit. Uložte ho a zkontrolujte ho jako obvykle.";

    public const string SenderMismatchWarning =
        "Adresa odesílatele není e-mail rodiče této přihlášky. Dokument je uložený ke kontrole, zkontrolujte, že patří k dítěti.";

    public const string ForeignSenderText =
        "Přílohu od jiného odesílatele uložte v aplikaci Tabormat. Asistent ukládá jen přílohy od ověřeného rodiče této přihlášky; adresu zástupce zadal rodič a nikdo ji neověřil.";

    private readonly IOrganizerRepository _organizers;
    private readonly IInboxRepository _inbox;
    private readonly IInboxAttachmentReader _attachments;
    private readonly IApplicationDocumentService _documents;
    private readonly IApplicationFileService _files;

    public InboxAttachmentSaveService(
        IOrganizerRepository organizers,
        IInboxRepository inbox,
        IInboxAttachmentReader attachments,
        IApplicationDocumentService documents,
        IApplicationFileService files)
    {
        _organizers = organizers;
        _inbox = inbox;
        _attachments = attachments;
        _documents = documents;
        _files = files;
    }

    public async Task<(SaveInboxAttachmentAsDocumentResponse? Response, string? Error, int StatusCode)> SaveAsDocumentAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid emailId, Guid attachmentId, SaveInboxAttachmentAsDocumentRequest request,
        CancellationToken cancellationToken = default)
    {
        var (source, error, statusCode) = await FindSourceAsync(
            organizerId, userId, isAdmin, emailId, attachmentId, request.ApplicationId, cancellationToken);
        if (source is null)
        {
            return (null, error, statusCode);
        }

        // The sender of an e-mail is an address that anybody can write: it decides what the organizer is warned about and whether he may approve at
        // once, never what he may save (he reads the document either way). Only the e-mail of the parent's account counts as the family's address (D-121): the address of a guardian is a text
        // the parent wrote. The verification is not asked for here (only a failed one blocks the approval below): a message read from the mailbox of the organizer has no check, and the organizer
        // sees the result of it and the address before he saves; the assistant has nobody to look, so it asks for both (CheckFamilySenderAsync).
        var matches = InboxService.IsAccountAddress(source.Application, source.Email.FromAddress);
        if (request.Approve && !matches)
        {
            return (null, SenderMismatchApproveError, 400);
        }

        if (request.Approve && source.Email.SenderVerification == SenderVerificationStatus.Failed)
        {
            return (null, SenderNotVerifiedApproveError, 400);
        }

        var (content, readError, readStatus) = await _attachments.ReadAsync(source.Email, source.Attachment, cancellationToken);
        if (content is null)
        {
            return (null, readError, readStatus);
        }

        using var stream = new MemoryStream(content, writable: false);
        var (uploaded, uploadError, uploadStatus) = await _documents.UploadOnBehalfAsync(
            request.ApplicationId, userId, request.RequiredDocumentId, source.Attachment.FileName, stream, content.Length, request.Approve,
            isAdmin, request.IssuedOn, cancellationToken);
        if (uploaded is null)
        {
            return (null, uploadError, uploadStatus);
        }

        return (new SaveInboxAttachmentAsDocumentResponse
        {
            DocumentId = uploaded.DocumentId,
            ApplicationId = uploaded.ApplicationId,
            Status = uploaded.Status,
            SenderMatchesApplication = matches,
            Warning = matches ? null : SenderMismatchWarning
        }, null, 201);
    }

    public async Task<(ApplicationFileResponse? Response, string? Error, int StatusCode)> SaveAsFileAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid emailId, Guid attachmentId, SaveInboxAttachmentAsFileRequest request,
        CancellationToken cancellationToken = default)
    {
        var (source, error, statusCode) = await FindSourceAsync(
            organizerId, userId, isAdmin, emailId, attachmentId, request.ApplicationId, cancellationToken);
        if (source is null)
        {
            return (null, error, statusCode);
        }

        var (content, readError, readStatus) = await _attachments.ReadAsync(source.Email, source.Attachment, cancellationToken);
        if (content is null)
        {
            return (null, readError, readStatus);
        }

        return await _files.AddFromInboxAsync(
            request.ApplicationId, userId, source.Email.Id, source.Attachment.FileName, content, request.Note, cancellationToken);
    }

    public async Task<(string? Error, int StatusCode)> CheckFamilySenderAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid emailId, Guid attachmentId, Guid applicationId, CancellationToken cancellationToken = default)
    {
        var (source, error, statusCode) = await FindSourceAsync(organizerId, userId, isAdmin, emailId, attachmentId, applicationId, cancellationToken);
        if (source is null)
        {
            return (error, statusCode);
        }

        // Both halves (D-121): a sender that is not verified can be anybody (the address is the first thing a forger writes), and the address has to be the e-mail of the parent's account, the one
        // address of the family that nobody writes freely (a guardian's address is a text the parent wrote, so it makes no sender of the family). The verification vouches for the domain of the
        // address, not for its mailbox: whoever may sign for the domain (a school, a firm, a family's own domain) passes it with any address of the domain. So it is not a proof of the
        // owner of a mailbox, and what an assistant saves stays bound by the other limits: it is never approved, and it is only a file or a document a person reads (D-121, finding 3).
        return InboxService.IsVerifiedFamilySender(source.Application, source.Email.FromAddress, source.Email.SenderVerification) ? (null, 200) : (ForeignSenderText, 400);
    }

    private sealed record Source(InboundEmail Email, InboundEmailAttachment Attachment, Models.InboxApplicationRow Application);

    // The mailbox gate first (the admin is refused before anything is read), then the e-mail and its attachment of this organizer, then the
    // application: a submitted one of this organizer, otherwise it does not exist for him.
    private async Task<(Source? Source, string? Error, int StatusCode)> FindSourceAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid emailId, Guid attachmentId, Guid applicationId, CancellationToken cancellationToken)
    {
        var (denied, deniedStatus) = await InboxAccess.AuthorizeAsync(_organizers, organizerId, userId, isAdmin, cancellationToken);
        if (denied is not null)
        {
            return (null, denied, deniedStatus);
        }

        var email = await _inbox.GetAsync(organizerId, emailId, cancellationToken);
        if (email is null)
        {
            return (null, InboxService.MessageNotFound, 404);
        }

        var attachment = email.Attachments.FirstOrDefault(a => a.Id == attachmentId);
        if (attachment is null)
        {
            return (null, InboxService.AttachmentNotFound, 404);
        }

        var application = await _inbox.GetApplicationAsync(organizerId, applicationId, cancellationToken);
        return application is null
            ? (null, ResourceAccess.ApplicationNotFound, 404)
            : (new Source(email, attachment, application), null, 200);
    }
}
