using Tabormat.Shared.DTOs;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Services;

public class ApplicationDocumentService : IApplicationDocumentService
{
    private readonly TeamAccess? _team;
    private readonly IApplicationRepository _applicationRepository;
    private readonly ICampRepository _campRepository;
    private readonly ICampRequiredDocumentRepository _requiredDocumentRepository;
    private readonly IApplicationDocumentRepository _applicationDocumentRepository;
    private readonly IFileStorageService _fileStorageService;
    private readonly IEmailQueueService _emailQueueService;
    private readonly IEmailTemplateRenderer _emailTemplateRenderer;
    private readonly IChildInfoRepository _childInfoRepository;
    private readonly IApplicationEmailLogRepository _applicationEmailLogRepository;
    private readonly IOrganizerMailIdentityService _mailIdentityService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public ApplicationDocumentService(
        IApplicationRepository applicationRepository,
        ICampRepository campRepository,
        ICampRequiredDocumentRepository requiredDocumentRepository,
        IApplicationDocumentRepository applicationDocumentRepository,
        IFileStorageService fileStorageService,
        IEmailQueueService emailQueueService,
        IEmailTemplateRenderer emailTemplateRenderer,
        IChildInfoRepository childInfoRepository,
        IApplicationEmailLogRepository applicationEmailLogRepository,
        IOrganizerMailIdentityService mailIdentityService,
        IUnitOfWork unitOfWork,
        TimeProvider timeProvider,
        TeamAccess? team = null)
    {
        _team = team;
        _applicationRepository = applicationRepository;
        _campRepository = campRepository;
        _requiredDocumentRepository = requiredDocumentRepository;
        _applicationDocumentRepository = applicationDocumentRepository;
        _fileStorageService = fileStorageService;
        _emailQueueService = emailQueueService;
        _emailTemplateRenderer = emailTemplateRenderer;
        _childInfoRepository = childInfoRepository;
        _applicationEmailLogRepository = applicationEmailLogRepository;
        _mailIdentityService = mailIdentityService;
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
    }

    private DateTime UtcNow => _timeProvider.GetUtcNow().UtcDateTime;

    public async Task<(UploadApplicationDocumentResponse? Response, string? Error, int StatusCode)> UploadDocumentAsync(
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
        bool draftOnly = false)
    {
        // Check application exists and load camp (with the organizer: the e-mail about the received document is sent in his name)
        var application = await _applicationRepository.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, "Přihláška nenalezena.", 404);
        }

        // Check ownership - parent must own the application
        var access = ResourceAccess.ForApplicationWrite(application, new Caller(parentUserId, isAdmin), "Nemáte oprávnění nahrávat dokumenty pro tuto přihlášku.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        if (application.DraftProfileId != draftProfileId || (draftOnly && application.SubmittedAt is not null))
            return (null, ResourceAccess.DraftChanged, 409);
        return await StoreAndConfirmAsync(application, requiredDocumentId, fileName, fileStream, fileSizeBytes, issuedOn, reusedFromDocumentId: null, cancellationToken);
    }

    /// <summary>
    /// The parent's own way in of a document, shared by the upload and the reuse of a document of an earlier application (D-140): the document and the e-mail that confirms it are committed together
    /// (D-023), a failure of the e-mail leaves no document the parent was not told about, and no stored file.
    /// </summary>
    private async Task<(UploadApplicationDocumentResponse? Response, string? Error, int StatusCode)> StoreAndConfirmAsync(
        CampApplication application,
        Guid requiredDocumentId,
        string fileName,
        Stream fileStream,
        long fileSizeBytes,
        DateTime? issuedOn,
        Guid? reusedFromDocumentId,
        CancellationToken cancellationToken)
    {
        string? storedPath = null;
        try
        {
            return await _unitOfWork.ExecuteInTransactionAsync<(UploadApplicationDocumentResponse? Response, string? Error, int StatusCode)>(async ct =>
            {
                // Participate in the draft's xmin check if another tab chooses a profile during the upload.
                if (application.SubmittedAt is null) application.UpdatedAt = UtcNow;
                var (document, error, statusCode) = await StoreDocumentAsync(
                    application, requiredDocumentId, fileName, fileStream, fileSizeBytes, uploadedByUserId: null, issuedOn, reusedFromDocumentId, ct);
                if (document is null)
                {
                    return (null, error, statusCode);
                }

                storedPath = document.StoragePath;
                await QueueDocumentReceivedAsync(application, document, sentByUserId: null, ct);
                return (ToUploadResponse(document, document.Status, application.Camp), null, 201);
            }, cancellationToken);
        }
        catch
        {
            await DeleteStoredAsync(storedPath);
            throw;
        }
    }

    /// <summary>
    /// The organizer saves a file in the name of the parent (an attachment of an e-mail of his mailbox, D-098): the same checks as the
    /// parent's upload (state of the application, document of this camp, type, size, content, replacement only of a missing or rejected
    /// document), and the document carries <see cref="ApplicationDocument.UploadedByUserId"/>. With <paramref name="approve"/> the document
    /// is approved at once through the review of <see cref="ReviewDocumentAsync"/> (the parent gets the e-mail about it), all in one
    /// transaction: when the approval fails nothing is saved and the stored file is deleted.
    /// </summary>
    public async Task<(UploadApplicationDocumentResponse? Response, string? Error, int StatusCode)> UploadOnBehalfAsync(
        Guid applicationId,
        Guid organizerUserId,
        Guid requiredDocumentId,
        string fileName,
        Stream fileStream,
        long fileSizeBytes,
        bool approve,
        bool isAdmin = false,
        DateTime? issuedOn = null,
        CancellationToken cancellationToken = default)
    {
        string? storedPath = null;
        try
        {
            return await _unitOfWork.ExecuteInTransactionAsync<(UploadApplicationDocumentResponse? Response, string? Error, int StatusCode)>(async ct =>
            {
                var application = await _applicationRepository.GetByIdWithCampAndOrganizerAsync(applicationId, ct);
                if (application is null)
                {
                    return (null, "Přihláška nenalezena.", 404);
                }

                // A draft of a parent does not exist for the organizer (404); the admin never writes in the name of a parent (D-050).
                var access = ResourceAccess.ForApplicationAsOrganizer(application, new Caller(organizerUserId, isAdmin, _team), AccessIntent.Write,
                    "Nemáte oprávnění nahrávat dokumenty pro tuto přihlášku.");
                if (access.IsDenied)
                {
                    return (null, access.Error, access.StatusCode);
                }

                var (document, error, statusCode) = await StoreDocumentAsync(
                    application, requiredDocumentId, fileName, fileStream, fileSizeBytes, organizerUserId, issuedOn, reusedFromDocumentId: null, ct);
                if (document is null)
                {
                    return (null, error, statusCode);
                }

                storedPath = document.StoragePath;
                var status = document.Status;
                if (approve)
                {
                    var (review, reviewError, reviewStatusCode) = await ReviewDocumentCoreAsync(
                        applicationId, document.Id, organizerUserId,
                        new ReviewDocumentRequest { NewStatus = ApplicationDocumentStatus.Approved }, isAdmin, ct);
                    if (review is null)
                    {
                        throw new OnBehalfApprovalException(reviewError ?? "Dokument se nepodařilo schválit.", reviewStatusCode);
                    }

                    status = review.Status;
                }
                else
                {
                    // Not approved at once: the parent gets the receipt; an approval at once sends the e-mail about the approval instead (D-139).
                    await QueueDocumentReceivedAsync(application, document, organizerUserId, ct);
                }

                return (ToUploadResponse(document, status, application.Camp), null, 201);
            }, cancellationToken);
        }
        catch (OnBehalfApprovalException ex)
        {
            // The transaction was rolled back with the exception: the row is gone, so is the file.
            await DeleteStoredAsync(storedPath);
            return (null, ex.Message, ex.StatusCode);
        }
        catch
        {
            await DeleteStoredAsync(storedPath);
            throw;
        }
    }

    /// <summary>
    /// Tells the parent that his document arrived and waits for the review (<c>document_received</c>, D-139): the template of the event (the organizer's own wording or the system one) with the
    /// signature, sent in the name of the organizer like the other e-mails about documents. Nothing for an unsent draft (the organizer does not see it yet and the confirmation of the submission
    /// follows) and nothing when the organizer switched it off for the event. The name in the e-mail is the name of the required document, never the name of the file.
    /// </summary>
    private async Task QueueDocumentReceivedAsync(CampApplication application, ApplicationDocument document, Guid? sentByUserId, CancellationToken cancellationToken)
    {
        if (application.SubmittedAt is null || !application.Camp.SendDocumentReceivedEmail)
        {
            return;
        }

        const string templateCode = "document_received";
        var camp = application.Camp;
        var documentName = document.RequiredDocument.Name;
        var childInfo = await _childInfoRepository.GetByApplicationIdAsync(application.Id, cancellationToken);
        var variables = new Dictionary<string, string>
        {
            ["campName"] = camp.Name,
            ["childName"] = childInfo?.FirstName ?? string.Empty,
            ["childSurname"] = childInfo?.LastName ?? string.Empty,
            ["documentName"] = documentName,
            ["organizerName"] = camp.Organizer?.OrganizationName ?? string.Empty,
            ["organizerEmail"] = camp.Organizer?.ContactEmail ?? string.Empty,
            ["organizerPhone"] = camp.Organizer?.ContactPhone ?? string.Empty,
            ["applicationUrl"] = _emailTemplateRenderer.BuildOrganizerApplicationUrl(application.CampId, application.Id),
            ["parentApplicationUrl"] = _emailTemplateRenderer.BuildParentApplicationUrl(application.Id)
        };

        var (rendered, _, renderCode) = await _emailTemplateRenderer.RenderAsync(templateCode, application.CampId, variables, cancellationToken);

        // Sent as HTML: every interpolated value is encoded (B-002).
        var fallbackSubject = $"Dokument přijat – {camp.Name}";
        var fallbackBody = $"Váš dokument '{EmailHtml.Encode(documentName)}' ({EmailHtml.Encode(camp.Name)}) jsme přijali a zkontrolujeme ho.";
        var subject = renderCode == 200 && rendered != null ? rendered.Subject : fallbackSubject;
        var identity = await _mailIdentityService.GetAsync(camp, cancellationToken);
        var email = new EmailMessage
        {
            TemplateCode = templateCode,
            To = application.Parent.Email,
            Subject = subject,
            Body = renderCode == 200 && rendered != null ? rendered.Body : await _emailTemplateRenderer.AppendSignatureAsync(fallbackBody, application.CampId, cancellationToken),
            ReplyTo = identity.ReplyTo,
            ReplyToName = identity.ReplyToName,
            OrganizerId = identity.OrganizerId,
            CorrelationId = document.Id
        };

        // History entry only for an e-mail that was actually queued (domain#19).
        if (await _emailQueueService.PublishEmailAsync(email, cancellationToken))
        {
            await _applicationEmailLogRepository.AddAsync(SentEmailLog.Create(
                application.Id, email, ApplicationEmailType.System, UtcNow, sentByUserId), cancellationToken);
            await _applicationEmailLogRepository.SaveChangesAsync(cancellationToken);
        }
    }

    /// <summary>
    /// The organizer removes a document he saved in the name of the parent (D-098): its row and its file, in any state, without an e-mail.
    /// A document the parent uploaded is not his to remove (409).
    /// </summary>
    public async Task<(string? Error, int StatusCode)> DeleteDocumentUploadedOnBehalfAsync(
        Guid applicationId,
        Guid documentId,
        Guid organizerUserId,
        bool isAdmin = false,
        CancellationToken cancellationToken = default)
    {
        var document = await _applicationDocumentRepository.GetByIdWithNavigationAsync(documentId, cancellationToken);
        if (document is null)
        {
            return ("Dokument nenalezen.", 404);
        }

        if (document.ApplicationId != applicationId)
        {
            return ("Dokument nepatří k této přihlášce.", 404);
        }

        var access = ResourceAccess.ForApplicationAsOrganizer(document.Application, new Caller(organizerUserId, isAdmin, _team), AccessIntent.Write,
            "Nemáte oprávnění odebírat dokumenty této přihlášky.", "Dokument nenalezen.");
        if (access.IsDenied)
        {
            return (access.Error, access.StatusCode);
        }

        if (document.UploadedByUserId is null)
        {
            return ("Dokument nahrál rodič, pořadatel ho odebrat nemůže.", 409);
        }

        _applicationDocumentRepository.Remove(document);
        await _applicationDocumentRepository.SaveChangesAsync(cancellationToken);

        // Only after the row is gone, so a failed save never leaves a row without its file.
        await DeleteStoredAsync(document.StoragePath);
        return (null, 204);
    }

    private sealed class OnBehalfApprovalException(string error, int statusCode) : Exception(error)
    {
        public int StatusCode { get; } = statusCode;
    }

    private async Task DeleteStoredAsync(string? storagePath)
    {
        if (!string.IsNullOrEmpty(storagePath))
        {
            await _fileStorageService.DeleteFileAsync(storagePath, CancellationToken.None);
        }
    }

    private static UploadApplicationDocumentResponse ToUploadResponse(ApplicationDocument document, ApplicationDocumentStatus status, Camp camp) => new()
    {
        DocumentId = document.Id,
        ApplicationId = document.ApplicationId,
        RequiredDocumentId = document.RequiredDocumentId,
        FileName = document.FileName,
        FileSize = document.FileSize,
        ContentType = document.ContentType,
        Status = status,
        UploadedAt = document.UploadedAt,
        IssuedOn = document.IssuedOn,
        Validity = DocumentValidityRules.Evaluate(document.RequiredDocument, document.IssuedOn, camp.EndDate).State
    };

    /// <summary>One document of the list the parent and the organizer read, with the validity of the document on the last day of the event (D-138) and where its original is (D-141).</summary>
    internal static ApplicationDocumentListItemResponse ToListItem(ApplicationDocument d, Camp camp)
    {
        var validity = DocumentValidityRules.Evaluate(d.RequiredDocument, d.IssuedOn, camp.EndDate);
        return new ApplicationDocumentListItemResponse
        {
            Id = d.Id,
            RequiredDocumentId = d.RequiredDocumentId,
            RequiredDocumentName = d.RequiredDocument.Name,
            FileName = d.FileName,
            FileSize = d.FileSize,
            ContentType = DocumentFileTypes.ContentTypeOf(Path.GetExtension(d.FileName)),
            Status = d.Status,
            ReviewComment = d.ReviewComment,
            UploadedAt = d.UploadedAt,
            ReviewedAt = d.ReviewedAt,
            UploadedByOrganizer = d.UploadedByUserId is not null,
            IssuedOn = d.IssuedOn,
            Validity = validity.State,
            ValidUntil = validity.ValidUntil,
            ValidityDetail = validity.IsExpired ? DocumentValidityRules.ExpiredDetail(validity, camp.EndDate) : null,
            ValidityAcceptedAnyway = d.ValidityAcceptedAt is not null,
            RequiresIssueDate = d.RequiredDocument.RequiresIssueDate || d.RequiredDocument.ValidityMonths is not null,
            RequiresOriginal = d.RequiredDocument.RequiresOriginal,
            OriginalPresentedAt = d.OriginalPresentedAt,
            OriginalReturnedAt = d.OriginalReturnedAt,
            IsReused = d.ReusedFromDocumentId is not null
        };
    }

    /// <summary>
    /// What the parent's upload and the organizer's upload in the name of the parent share: the state of the application, the required
    /// document, the type, the size and the content of the file, the replacement rule, the storage and the saved row.
    /// </summary>
    private async Task<(ApplicationDocument? Document, string? Error, int StatusCode)> StoreDocumentAsync(
        CampApplication application,
        Guid requiredDocumentId,
        string fileName,
        Stream fileStream,
        long fileSizeBytes,
        Guid? uploadedByUserId,
        DateTime? issuedOn,
        Guid? reusedFromDocumentId,
        CancellationToken cancellationToken)
    {
        var applicationId = application.Id;

        // Ke zrušené nebo zamítnuté přihlášce se dokumenty už nenahrávají (pořadatel by je musel zbytečně kontrolovat)
        if (application.Status is ApplicationStatus.Cancelled or ApplicationStatus.Rejected)
        {
            return (null, "Ke zrušené nebo zamítnuté přihlášce nelze nahrávat dokumenty.", 400);
        }

        // Check required document exists
        var requiredDocument = await _requiredDocumentRepository.GetByIdAsync(requiredDocumentId, cancellationToken);
        if (requiredDocument is null)
        {
            return (null, "Požadovaný dokument nenalezen.", 404);
        }

        // Check required document belongs to the camp of this application
        if (requiredDocument.CampId != application.CampId)
        {
            return (null, $"Požadovaný dokument nepatří k {EventTypeLabelService.GetName(application.Camp.EventType, CzechCase.Dative)} této přihlášky.", 400);
        }

        // The issue date (D-138): the parent enters it when the type asks for it; the organizer saving an attachment of an e-mail may leave it and fill it in at the review. A date nobody can have
        // (in the future, long ago) is refused, a stored date is the Prague calendar day at 00:00 UTC like every other date of a document.
        DateTime? storedIssuedOn = null;
        if (issuedOn is { } given)
        {
            if (DocumentValidityRules.IssueDateError(given, PragueTime.ToPragueDate(UtcNow)) is { } dateError)
            {
                return (null, dateError, 400);
            }

            storedIssuedOn = PragueTime.ToStoredCalendarDate(given);
        }
        else if ((requiredDocument.RequiresIssueDate || requiredDocument.ValidityMonths is not null) && uploadedByUserId is null)
        {
            return (null, "Zadejte datum vystavení dokumentu.", 400);
        }

        // Validate file type against the types the organizer allowed for this document, and against the fixed
        // whitelist (B5): an organizer-chosen type outside the whitelist never makes it uploadable.
        var fileExtension = DocumentFileTypes.Normalize(Path.GetExtension(fileName));
        var allowedTypes = requiredDocument.AllowedFileTypes.Select(DocumentFileTypes.Normalize).ToArray();
        if (!allowedTypes.Contains(fileExtension) || !DocumentFileTypes.IsSupported(fileExtension))
        {
            return (null, $"Typ souboru '{fileExtension}' není povolen. Povolené typy: {string.Join(", ", requiredDocument.AllowedFileTypes)}", 400);
        }

        // Validate file size against global 20 MB limit
        const int maxFileSizeMB = 20;
        const long maxSizeBytes = maxFileSizeMB * 1024L * 1024L;
        if (fileSizeBytes > maxSizeBytes)
        {
            return (null, $"Soubor překračuje maximální povolenou velikost {maxFileSizeMB} MB.", 400);
        }

        // The content has to be what the extension claims (a renamed HTML/SVG/executable is refused).
        if (!await DocumentFileTypes.HasMatchingSignatureAsync(fileStream, fileExtension, cancellationToken))
        {
            return (null, $"Obsah souboru neodpovídá jeho příponě '{fileExtension}'.", 400);
        }

        // Check if a document already exists for this required document
        var existingDocument = await _applicationDocumentRepository.GetByApplicationAndRequiredDocumentAsync(
            applicationId, requiredDocumentId, cancellationToken: cancellationToken);

        // An unsent draft is only the parent's own work in progress (the organizer cannot see it): a file uploaded by
        // mistake is replaced by uploading another one (D-048). A submitted application keeps its documents until the
        // organizer rejects one.
        // An expired document may be replaced unless the organizer accepted it anyway. Keep history when the organizer uploaded it or handled its original, or when the organizer uploads the replacement.
        var existingExpired = existingDocument is not null
            && existingDocument.ValidityAcceptedAt is null
            && DocumentValidityRules.Evaluate(requiredDocument, existingDocument.IssuedOn, application.Camp.EndDate).IsExpired;
        var replacedDocument = existingDocument is not null
            && uploadedByUserId is null && existingDocument.UploadedByUserId is null && existingDocument.OriginalPresentedAt is null
            && (application.SubmittedAt is null || (existingExpired && existingDocument.Status == ApplicationDocumentStatus.PendingReview))
            ? existingDocument
            : null;
        if (existingDocument is not null && existingDocument.Status != ApplicationDocumentStatus.Rejected && !existingExpired
            && (replacedDocument is null || reusedFromDocumentId is not null))
        {
            return (null, "Pro tento požadavek již byl nahrán dokument. Opětovné nahrání je možné pouze u zamítnutých dokumentů.", 400);
        }

        // Upload file via storage service
        var (storagePath, storageError, storageStatusCode) = await _fileStorageService.UploadApplicationDocumentAsync(
            applicationId, requiredDocumentId, fileName, fileStream, fileSizeBytes, cancellationToken);

        if (storagePath is null)
        {
            return (null, storageError, storageStatusCode);
        }

        // Create ApplicationDocument entity
        var now = UtcNow;
        var document = new ApplicationDocument
        {
            Id = Guid.NewGuid(),
            ApplicationId = applicationId,
            RequiredDocumentId = requiredDocumentId,
            FileName = fileName,
            StoragePath = storagePath,
            FileSize = fileSizeBytes,
            ContentType = DocumentFileTypes.ContentTypeOf(fileExtension),
            Status = ApplicationDocumentStatus.PendingReview,
            UploadedAt = now,
            UploadedByUserId = uploadedByUserId,
            IssuedOn = storedIssuedOn,
            ReusedFromDocumentId = reusedFromDocumentId,
            RequiredDocument = requiredDocument,
            CreatedAt = now,
            UpdatedAt = now
        };

        try
        {
            await _applicationDocumentRepository.AddAsync(document, cancellationToken);
            if (replacedDocument is not null)
            {
                _applicationDocumentRepository.Remove(replacedDocument);
            }

            await _applicationDocumentRepository.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            // A file without a row (it may be a child's health document) would stay on the disk for good.
            await DeleteStoredAsync(storagePath);
            throw;
        }

        // The replaced file may be someone else's health document: it does not stay on disk. Only after the new
        // document is saved, so a failed save never leaves the parent without a file.
        if (replacedDocument is not null && !string.IsNullOrEmpty(replacedDocument.StoragePath))
        {
            await _fileStorageService.DeleteFileAsync(replacedDocument.StoragePath, cancellationToken);
        }

        return (document, null, 201);
    }

    /// <summary>
    /// Removes a document the parent uploaded to an unsent draft (B-066): its row and its file, so a document uploaded
    /// by mistake (even an optional one nobody wants to send) does not go to the organizer. A submitted application
    /// keeps its documents (409): the organizer reviews them and only a rejected one is uploaded again.
    /// </summary>
    public async Task<(string? Error, int StatusCode)> DeleteDraftDocumentAsync(
        Guid applicationId,
        Guid documentId,
        Guid parentUserId,
        bool isAdmin = false,
        CancellationToken cancellationToken = default)
    {
        var document = await _applicationDocumentRepository.GetByIdWithNavigationAsync(documentId, cancellationToken);
        if (document is null)
        {
            return ("Dokument nenalezen.", 404);
        }

        if (document.ApplicationId != applicationId)
        {
            return ("Dokument nepatří k této přihlášce.", 404);
        }

        // Ownership before the state of the application: a foreign caller (and the admin, D-050) learns nothing about it.
        var access = ResourceAccess.ForApplicationWrite(document.Application, new Caller(parentUserId, isAdmin),
            "Nemáte oprávnění odebírat dokumenty této přihlášky.");
        if (access.IsDenied)
        {
            return (access.Error, access.StatusCode);
        }

        if (document.Application.SubmittedAt is not null)
        {
            return ("Dokument odeslané přihlášky nelze odebrat.", 409);
        }

        document.Application.UpdatedAt = UtcNow;
        _applicationDocumentRepository.Remove(document);
        await _applicationDocumentRepository.SaveChangesAsync(cancellationToken);

        // The file may hold the child's health data: it does not stay on disk. Only after the row is gone, so a failed
        // save never leaves a row without its file.
        if (!string.IsNullOrEmpty(document.StoragePath))
        {
            await _fileStorageService.DeleteFileAsync(document.StoragePath, cancellationToken);
        }

        return (null, 204);
    }

    // D-023: the business change and the e-mails it queues in the outbox (same DbContext) are committed in one
    // transaction - a failure in between leaves neither.
    public Task<(ReviewDocumentResponse? Response, string? Error, int StatusCode)> ReviewDocumentAsync(
        Guid applicationId,
        Guid documentId,
        Guid reviewerUserId,
        ReviewDocumentRequest request,
        bool isAdmin,
        CancellationToken cancellationToken = default) =>
        _unitOfWork.ExecuteInTransactionAsync(ct => ReviewDocumentCoreAsync(applicationId, documentId, reviewerUserId, request, isAdmin, ct), cancellationToken);

    private async Task<(ReviewDocumentResponse? Response, string? Error, int StatusCode)> ReviewDocumentCoreAsync(
        Guid applicationId,
        Guid documentId,
        Guid reviewerUserId,
        ReviewDocumentRequest request,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        // PendingReview is no decision (the request's [EnumDataType] has already refused a number outside the enum;
        // the check stays for direct callers)
        var newStatus = request.NewStatus;
        if (!Enum.IsDefined(newStatus) || newStatus == ApplicationDocumentStatus.PendingReview)
        {
            return (null, "Neplatný stav. Povolené hodnoty: Approved, Rejected.", 400);
        }

        // Validate rejection reason
        if (newStatus == ApplicationDocumentStatus.Rejected && string.IsNullOrWhiteSpace(request.Comment))
        {
            return (null, "Komentář je povinný při zamítnutí dokumentu.", 400);
        }

        // Load document with navigation chain
        var document = await _applicationDocumentRepository.GetByIdWithNavigationAsync(documentId, cancellationToken);
        if (document is null)
        {
            return (null, "Dokument nenalezen.", 404);
        }

        // Check document belongs to the specified application
        if (document.ApplicationId != applicationId)
        {
            return (null, "Dokument nepatří k této přihlášce.", 404);
        }

        // Authorization: check organizer ownership or admin bypass
        // Neodeslaný draft pořadateli neexistuje ani pro kontrolu dokumentů (jen admin)
        var access = ResourceAccess.ForApplicationAsOrganizer(document.Application, new Caller(reviewerUserId, isAdmin, _team), AccessIntent.Write, "Nemáte oprávnění kontrolovat dokumenty pro tuto přihlášku.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // An already approved document may need a new validity decision after its issue date was corrected.
        var acceptingApproved = document.Status == ApplicationDocumentStatus.Approved
            && newStatus == ApplicationDocumentStatus.Approved && request.AcceptInvalid;
        if (document.Status != ApplicationDocumentStatus.PendingReview && !acceptingApproved)
        {
            return (null, "Kontrolovat lze pouze dokumenty ve stavu Čeká na kontrolu.", 400);
        }

        var now = UtcNow;
        if (newStatus == ApplicationDocumentStatus.Approved)
        {
            // The approval of a document whose date is unknown or whose validity ends before the end of the event is an explicit act (D-138): the date is filled in first, and an expired
            // document is accepted anyway only when the organizer says so, which is recorded with the document and shown as a label.
            var required = document.RequiredDocument;
            if ((required.RequiresIssueDate || required.ValidityMonths is not null) && document.IssuedOn is null)
            {
                return (null, "Doplňte datum vystavení dokumentu, než ho schválíte.", 400);
            }

            var validity = DocumentValidityRules.Evaluate(required, document.IssuedOn, document.Application.Camp.EndDate);
            if (validity.IsExpired)
            {
                if (!request.AcceptInvalid)
                {
                    return (null, $"Dokument je neplatný. {DocumentValidityRules.ExpiredDetail(validity, document.Application.Camp.EndDate)} Schválit ho lze jen výslovně („Přijmout i tak“).", 400);
                }

                if (!acceptingApproved || document.ValidityAcceptedAt is null)
                {
                    document.ValidityAcceptedAt = now;
                    document.ValidityAcceptedByUserId = reviewerUserId;
                    if (acceptingApproved)
                    {
                        document.UpdatedAt = now;
                        await _applicationDocumentRepository.SaveChangesAsync(cancellationToken);
                    }
                }
            }
            else if (acceptingApproved)
            {
                return (null, "Platnost dokumentu končí až po akci, není třeba jej přijímat i tak.", 400);
            }

            if (acceptingApproved)
            {
                return (ToReviewResponse(document), null, 200);
            }
        }

        // Update document
        document.Status = newStatus;
        document.ReviewComment = request.Comment;
        document.ReviewedAt = now;
        document.ReviewedByUserId = reviewerUserId;
        document.UpdatedAt = now;

        await _applicationDocumentRepository.SaveChangesAsync(cancellationToken);

        // Send email notification to parent via template renderer
        var docTemplateCode = newStatus == ApplicationDocumentStatus.Approved
            ? "document_approved"
            : "document_rejected";

        var parentEmail = document.Application.Parent.Email;
        var campName = document.Application.Camp.Name;

        var docFallbackSubject = newStatus == ApplicationDocumentStatus.Approved
            ? $"Dokument schválen – {campName}"
            : $"Dokument zamítnut – {campName}";

        // Sent as HTML: every interpolated value is encoded (B-002).
        var docFallbackBody = newStatus == ApplicationDocumentStatus.Approved
            ? $"Váš dokument '{EmailHtml.Encode(document.FileName)}' ({EmailHtml.Encode(campName)}) byl schválen."
            : $"Váš dokument '{EmailHtml.Encode(document.FileName)}' ({EmailHtml.Encode(campName)}) byl zamítnut. " +
              $"Důvod: {EmailHtml.Encode(request.Comment)}";

        var docChildInfo = await _childInfoRepository.GetByApplicationIdAsync(document.ApplicationId, cancellationToken);
        var docVariables = new Dictionary<string, string>
        {
            ["campName"] = campName,
            ["childName"] = docChildInfo?.FirstName ?? string.Empty,
            ["childSurname"] = docChildInfo?.LastName ?? string.Empty,
            ["documentName"] = document.FileName,
            ["rejectionReason"] = request.Comment ?? string.Empty,
            ["organizerName"] = document.Application.Camp.Organizer?.OrganizationName ?? string.Empty,
            ["organizerEmail"] = document.Application.Camp.Organizer?.ContactEmail ?? string.Empty,
            ["organizerPhone"] = document.Application.Camp.Organizer?.ContactPhone ?? string.Empty,
            ["applicationUrl"] = _emailTemplateRenderer.BuildOrganizerApplicationUrl(document.Application.CampId, document.ApplicationId),
            ["parentApplicationUrl"] = _emailTemplateRenderer.BuildParentApplicationUrl(document.ApplicationId)
        };

        var (docRendered, _, docRenderCode) = await _emailTemplateRenderer.RenderAsync(
            docTemplateCode, document.Application.CampId, docVariables, cancellationToken);

        var docEmailSubject = docRenderCode == 200 && docRendered != null ? docRendered.Subject : docFallbackSubject;
        var identity = await _mailIdentityService.GetAsync(document.Application.Camp, cancellationToken);
        var docEmail = new EmailMessage
        {
            TemplateCode = docTemplateCode,
            To = parentEmail,
            Subject = docEmailSubject,
            Body = docRenderCode == 200 && docRendered != null ? docRendered.Body : await _emailTemplateRenderer.AppendSignatureAsync(docFallbackBody, document.Application.CampId, cancellationToken),
            ReplyTo = identity.ReplyTo,
            ReplyToName = identity.ReplyToName,
            OrganizerId = identity.OrganizerId,
            CorrelationId = document.Id
        };
        var queued = await _emailQueueService.PublishEmailAsync(docEmail, cancellationToken);

        // History entry only for an e-mail that was actually queued (domain#19).
        if (queued)
        {
            await _applicationEmailLogRepository.AddAsync(SentEmailLog.Create(
                document.ApplicationId, docEmail, ApplicationEmailType.System, UtcNow, reviewerUserId), cancellationToken);
            await _applicationEmailLogRepository.SaveChangesAsync(cancellationToken);
        }

        return (ToReviewResponse(document), null, 200);
    }

    private static ReviewDocumentResponse ToReviewResponse(ApplicationDocument document) => new()
    {
        DocumentId = document.Id,
        ApplicationId = document.ApplicationId,
        RequiredDocumentId = document.RequiredDocumentId,
        FileName = document.FileName,
        Status = document.Status,
        ReviewComment = document.ReviewComment,
        ReviewedAt = document.ReviewedAt,
        ReviewedByUserId = document.ReviewedByUserId,
        UpdatedAt = document.UpdatedAt,
        ValidityAcceptedAnyway = document.ValidityAcceptedAt is not null
    };

    /// <summary>
    /// The organizer fills in, corrects or removes the issue date of an uploaded document (D-138), at the review or later. A rejected document is not changed. Changing the date takes back an
    /// "accepted anyway" of the document: the decision was made about the other date.
    /// </summary>
    public async Task<(ApplicationDocumentListItemResponse? Response, string? Error, int StatusCode)> SetIssuedOnAsync(
        Guid applicationId,
        Guid documentId,
        Guid organizerUserId,
        DateTime? issuedOn,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        var document = await _applicationDocumentRepository.GetByIdWithNavigationAsync(documentId, cancellationToken);
        if (document is null || document.ApplicationId != applicationId)
        {
            return (null, "Dokument nenalezen.", 404);
        }

        // Neodeslaný draft pořadateli neexistuje; admin do dokumentů nezapisuje (D-050)
        var access = ResourceAccess.ForApplicationAsOrganizer(document.Application, new Caller(organizerUserId, isAdmin, _team), AccessIntent.Write,
            "Nemáte oprávnění měnit dokumenty této přihlášky.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        if (document.Status == ApplicationDocumentStatus.Rejected)
        {
            return (null, "Zamítnutý dokument se nemění, rodič nahraje nový.", 400);
        }

        DateTime? stored = null;
        if (issuedOn is { } given)
        {
            if (DocumentValidityRules.IssueDateError(given, PragueTime.ToPragueDate(UtcNow)) is { } dateError)
            {
                return (null, dateError, 400);
            }

            stored = PragueTime.ToStoredCalendarDate(given);
        }

        if (document.IssuedOn != stored)
        {
            document.IssuedOn = stored;
            document.ValidityAcceptedAt = null;
            document.ValidityAcceptedByUserId = null;
            document.UpdatedAt = UtcNow;
            await _applicationDocumentRepository.SaveChangesAsync(cancellationToken);
        }

        return (ToListItem(document, document.Application.Camp), null, 200);
    }

    public async Task<(ApplicationDocumentListItemResponse? Response, string? Error, int StatusCode)> SetOriginalAsync(
        Guid applicationId,
        Guid documentId,
        Guid organizerUserId,
        DocumentOriginalState state,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        var document = await _applicationDocumentRepository.GetByIdWithNavigationAsync(documentId, cancellationToken);
        if (document is null || document.ApplicationId != applicationId)
        {
            return (null, "Dokument nenalezen.", 404);
        }

        // A draft does not exist for the organizer; the admin does not write to documents (D-050)
        var access = ResourceAccess.ForApplicationAsOrganizer(document.Application, new Caller(organizerUserId, isAdmin, _team), AccessIntent.Write,
            "Nemáte oprávnění měnit dokumenty této přihlášky.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        if (!Enum.IsDefined(state))
        {
            return (null, "Neplatný stav originálu.", 400);
        }

        if (!document.RequiredDocument.RequiresOriginal)
        {
            return (null, "Originál tohoto dokumentu se nekontroluje.", 400);
        }

        if (document.Status == ApplicationDocumentStatus.Rejected && document.OriginalPresentedAt is null)
        {
            return (null, "Zamítnutý dokument nemá originál ke kontrole, rodič nahraje nový.", 400);
        }

        // The times come from the clock of the server, never from the caller. Setting the state a document is in already changes nothing.
        var now = UtcNow;
        var current = document.OriginalReturnedAt is not null ? DocumentOriginalState.Returned
            : document.OriginalPresentedAt is not null ? DocumentOriginalState.Presented
            : DocumentOriginalState.None;
        if (state != current)
        {
            switch (state)
            {
                case DocumentOriginalState.None:
                    document.OriginalPresentedAt = null;
                    document.OriginalReturnedAt = null;
                    break;
                case DocumentOriginalState.Presented:
                    document.OriginalPresentedAt ??= now;
                    document.OriginalReturnedAt = null;
                    break;
                case DocumentOriginalState.Returned:
                    if (document.OriginalPresentedAt is null)
                    {
                        return (null, "Vrátit lze jen originál, který byl předložen.", 400);
                    }

                    document.OriginalReturnedAt = now;
                    break;
            }

            document.UpdatedAt = now;
            await _applicationDocumentRepository.SaveChangesAsync(cancellationToken);
        }

        return (ToListItem(document, document.Application.Camp), null, 200);
    }

    public async Task<(List<ApplicationDocumentListItemResponse>? Response, string? Error, int StatusCode)> GetDocumentsAsync(
        Guid applicationId,
        Guid userId,
        string userRole,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        // Load application with camp and organizer navigation
        var application = await _applicationRepository.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, "Přihláška nenalezena.", 404);
        }

        // Documents are read with the caller's role: a Parent account as the parent, an Organizer account as the organizer.
        // Neodeslaný draft vidí jen rodič (a admin); pořadateli neexistuje
        var access = ResourceAccess.ForApplicationRead(application, new Caller(userId, isAdmin, _team),
            "Nemáte oprávnění zobrazit dokumenty pro tuto přihlášku.", actingRole: userRole);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // Load documents
        var documents = await _applicationDocumentRepository.GetByApplicationIdAsync(applicationId, cancellationToken);

        var response = documents.Select(d => ToListItem(d, application.Camp)).ToList();

        return (response, null, 200);
    }

    /// <summary>
    /// The documents of the parent's earlier applications he can use again for the required documents of the event <paramref name="campId"/> (D-140), at most one per required document: the newest
    /// that fits (<see cref="DocumentReuseRules"/>). The child is the one the parent names (the wizard has not saved it yet), the account is the parent's own, so nothing of anybody else is
    /// ever offered. <paramref name="exceptApplicationId"/> is the application the document is for (its own documents are not offered to itself). The check on the server is repeated at the
    /// reuse, against the saved data of the child.
    /// </summary>
    public async Task<(List<ReusableDocumentResponse>? Response, string? Error, int StatusCode)> GetReusableDocumentsAsync(
        Guid parentUserId,
        bool isAdmin,
        Guid campId,
        Guid? exceptApplicationId,
        string childFirstName,
        string childLastName,
        DateTime? childDateOfBirth,
        CancellationToken cancellationToken = default)
    {
        var caller = new Caller(parentUserId, isAdmin);
        var own = ResourceAccess.ForOwnWrite(caller);
        if (own.IsDenied)
        {
            return (null, own.Error, own.StatusCode);
        }

        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null || !await ResourceAccess.CanReadCampDefinitionsAsync(camp, caller, _applicationRepository, cancellationToken))
        {
            return (null, "Akce nenalezena.", 404);
        }

        if (exceptApplicationId is { } except)
        {
            var exceptApplication = await _applicationRepository.GetByIdWithCampAsync(except, cancellationToken);
            if (exceptApplication is null || ResourceAccess.ForApplicationWrite(exceptApplication, caller, "Nemáte oprávnění k této přihlášce.").IsDenied)
            {
                return (null, "Přihláška nenalezena.", 404);
            }
        }

        return (await FindReusableAsync(parentUserId, camp, exceptApplicationId, childFirstName, childLastName, childDateOfBirth, cancellationToken), null, 200);
    }

    /// <summary>
    /// The same offers for an application that exists (D-140): the event, the account and the child are the application's own (an application without the data of the child yet has no offers),
    /// so the caller names nothing.
    /// </summary>
    public async Task<(List<ReusableDocumentResponse>? Response, string? Error, int StatusCode)> GetReusableDocumentsForApplicationAsync(
        Guid applicationId,
        Guid parentUserId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        var application = await _applicationRepository.GetByIdWithCampAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, "Přihláška nenalezena.", 404);
        }

        var access = ResourceAccess.ForApplicationWrite(application, new Caller(parentUserId, isAdmin), "Nemáte oprávnění k dokumentům této přihlášky.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var child = await _childInfoRepository.GetByApplicationIdAsync(application.Id, cancellationToken);
        if (child is null)
        {
            return ([], null, 200);
        }

        return (await FindReusableAsync(application.ParentId, application.Camp, application.Id, child.FirstName, child.LastName, child.DateOfBirth, cancellationToken), null, 200);
    }

    private async Task<List<ReusableDocumentResponse>> FindReusableAsync(
        Guid parentId,
        Camp camp,
        Guid? exceptApplicationId,
        string childFirstName,
        string childLastName,
        DateTime? childDateOfBirth,
        CancellationToken cancellationToken)
    {
        var targets = await _requiredDocumentRepository.GetByCampIdAsync(camp.Id, cancellationToken);
        var present = exceptApplicationId is { } applicationId
            ? await _applicationDocumentRepository.GetByApplicationIdAsync(applicationId, cancellationToken)
            : [];
        var latest = present.OrderByDescending(d => d.UploadedAt).GroupBy(d => d.RequiredDocumentId).ToDictionary(g => g.Key, g => g.First());
        var candidates = await _applicationDocumentRepository.GetReusableOfParentAsync(parentId, exceptApplicationId, cancellationToken);
        var children = await _childInfoRepository.GetByApplicationIdsAsync(candidates.Select(d => d.ApplicationId).Distinct().ToList(), cancellationToken);
        var ofTheChild = children
            .Where(c => DocumentReuseRules.SameChild(childFirstName, childLastName, childDateOfBirth, c))
            .Select(c => c.ApplicationId)
            .ToHashSet();

        var offers = new List<ReusableDocumentResponse>();
        foreach (var target in targets)
        {
            if (latest.TryGetValue(target.Id, out var existing)
                && existing.Status != ApplicationDocumentStatus.Rejected
                && (existing.ValidityAcceptedAt is not null || !DocumentValidityRules.Evaluate(target, existing.IssuedOn, camp.EndDate).IsExpired))
            {
                continue;
            }

            var best = candidates
                .Where(d => ofTheChild.Contains(d.ApplicationId) && DocumentReuseRules.Refusal(d, target, camp.EndDate) is null)
                .OrderByDescending(d => d.IssuedOn ?? DateTime.MinValue)
                .ThenByDescending(d => d.UploadedAt)
                .FirstOrDefault();
            if (best is not null)
            {
                offers.Add(ToOffer(best, target, camp));
            }
        }

        return offers;
    }

    /// <summary>
    /// The parent uses a document of an earlier application again (D-140): the file is copied as a new document of this application (<see cref="ApplicationDocument.ReusedFromDocumentId"/>
    /// names the source), waits for the review like any upload, and goes through every check of an upload (state of the application, the required document of this event, type, size, content,
    /// the replacement rule, the e-mail of the received document). The source has to be a document of an application of the same parent account (anything else is a document that does not
    /// exist for him: 404), of the same child as the saved data of this application, and usable for this required document (<see cref="DocumentReuseRules.Refusal"/>).
    /// </summary>
    public async Task<(UploadApplicationDocumentResponse? Response, string? Error, int StatusCode)> ReuseDocumentAsync(
        Guid applicationId,
        Guid parentUserId,
        Guid requiredDocumentId,
        Guid sourceDocumentId,
        bool isAdmin = false,
        CancellationToken cancellationToken = default,
        Guid? draftProfileId = null,
        bool draftOnly = false)
    {
        var application = await _applicationRepository.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, "Přihláška nenalezena.", 404);
        }

        var access = ResourceAccess.ForApplicationWrite(application, new Caller(parentUserId, isAdmin), "Nemáte oprávnění nahrávat dokumenty pro tuto přihlášku.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        if (application.DraftProfileId != draftProfileId || (draftOnly && application.SubmittedAt is not null))
            return (null, ResourceAccess.DraftChanged, 409);
        var target = await _requiredDocumentRepository.GetByIdAsync(requiredDocumentId, cancellationToken);
        if (target is null || target.CampId != application.CampId)
        {
            return (null, "Požadovaný dokument nenalezen.", 404);
        }

        // The ownership is decided here, on the server: only a document of an application of this parent account exists for him, another's is "not found" like a document that is not there.
        var source = await _applicationDocumentRepository.GetByIdWithNavigationAsync(sourceDocumentId, cancellationToken);
        if (source is null || source.Application.ParentId != application.ParentId || source.ApplicationId == application.Id)
        {
            return (null, "Dokument nenalezen.", 404);
        }

        var child = await _childInfoRepository.GetByApplicationIdAsync(application.Id, cancellationToken);
        if (child is null)
        {
            return (null, "Nejdřív vyplňte údaje o dítěti, podle nich se pozná, který dokument lze použít.", 400);
        }

        var sourceChild = await _childInfoRepository.GetByApplicationIdAsync(source.ApplicationId, cancellationToken);
        if (sourceChild is null || !DocumentReuseRules.SameChild(child.FirstName, child.LastName, child.DateOfBirth, sourceChild))
        {
            return (null, "Dokument patří k jinému dítěti.", 400);
        }

        if (DocumentReuseRules.Refusal(source, target, application.Camp.EndDate) is { } refusal)
        {
            return (null, refusal, 400);
        }

        var (fileBytes, fileError, fileStatusCode) = await _fileStorageService.GetFileAsync(source.StoragePath, cancellationToken);
        if (fileBytes is null)
        {
            return fileStatusCode == 404
                ? (null, "Soubor dokumentu už není k dispozici, nahrajte ho znovu.", 404)
                : (null, fileError ?? "Soubor dokumentu se nepodařilo načíst.", 500);
        }

        // The copy has its own file: the source can be deleted later (a draft, an erased application) without touching it.
        using var stream = new MemoryStream(fileBytes, writable: false);
        return await StoreAndConfirmAsync(application, requiredDocumentId, source.FileName, stream, fileBytes.LongLength, source.IssuedOn, source.Id, cancellationToken);
    }

    private static ReusableDocumentResponse ToOffer(ApplicationDocument source, CampRequiredDocument target, Camp camp) => new()
    {
        SourceDocumentId = source.Id,
        RequiredDocumentId = target.Id,
        SourceCampName = source.Application.Camp.Name,
        FileName = source.FileName,
        UploadedAt = source.UploadedAt,
        IssuedOn = source.IssuedOn,
        ValidUntil = DocumentValidityRules.Evaluate(target, source.IssuedOn, camp.EndDate).ValidUntil
    };

    public async Task<(byte[]? FileBytes, string? FileName, string? ContentType, string? Error, int StatusCode)> GetDocumentFileAsync(
        Guid applicationId,
        Guid documentId,
        Guid userId,
        string userRole,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        // Load document with navigation chain for authorization
        var document = await _applicationDocumentRepository.GetByIdWithNavigationAsync(documentId, cancellationToken);
        if (document is null)
        {
            return (null, null, null, "Dokument nenalezen.", 404);
        }

        // Check document belongs to the specified application
        if (document.ApplicationId != applicationId)
        {
            return (null, null, null, "Dokument nepatří k této přihlášce.", 404);
        }

        // Authorization check: parent owner, organizer owner, or admin, each with the caller's role (as for the list)
        // Dokument neodeslaného draftu vidí jen rodič (a admin); pořadateli neexistuje
        var access = ResourceAccess.ForApplicationRead(document.Application, new Caller(userId, isAdmin, _team),
            "Nemáte oprávnění stáhnout tento dokument.", "Dokument nenalezen.", actingRole: userRole);
        if (access.IsDenied)
        {
            return (null, null, null, access.Error, access.StatusCode);
        }

        // Retrieve file from storage
        var (fileBytes, fileError, fileStatusCode) = await _fileStorageService.GetFileAsync(document.StoragePath, cancellationToken);
        if (fileBytes is null)
        {
            return (null, null, null, fileError ?? "Soubor nenalezen.", fileStatusCode);
        }

        return (fileBytes, document.FileName, DocumentFileTypes.ContentTypeOf(Path.GetExtension(document.FileName)), null, 200);
    }
}
