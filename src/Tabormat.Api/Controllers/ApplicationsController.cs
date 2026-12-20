using Tabormat.Api.ApiKeys;
using Tabormat.Application.Authorization;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ApplicationsController : ControllerBase
{
    private readonly IApplicationLifecycleService _lifecycleService;
    private readonly IApplicationDraftService _draftService;
    private readonly IParticipantQueryService _queryService;
    private readonly IApplicationDocumentService _applicationDocumentService;
    private readonly IInvoiceIssuingService _invoiceIssuingService;
    private readonly IChildInfoService _childInfoService;
    private readonly IGuardianService _guardianService;
    private readonly IConsentsService _consentsService;
    private readonly ICustomFieldValueService _customFieldValueService;
    private readonly ICurrentUserService _currentUserService;
    private readonly IApplicationPrintFormService _printFormService;
    private readonly IPdfGeneratorService _pdfGeneratorService;

    public ApplicationsController(
        IApplicationLifecycleService lifecycleService,
        IApplicationDraftService draftService,
        IParticipantQueryService queryService,
        IApplicationDocumentService applicationDocumentService,
        IInvoiceIssuingService invoiceIssuingService,
        IChildInfoService childInfoService,
        IGuardianService guardianService,
        IConsentsService consentsService,
        ICustomFieldValueService customFieldValueService,
        ICurrentUserService currentUserService,
        IApplicationPrintFormService printFormService,
        IPdfGeneratorService pdfGeneratorService)
    {
        _lifecycleService = lifecycleService;
        _draftService = draftService;
        _queryService = queryService;
        _applicationDocumentService = applicationDocumentService;
        _invoiceIssuingService = invoiceIssuingService;
        _childInfoService = childInfoService;
        _guardianService = guardianService;
        _consentsService = consentsService;
        _customFieldValueService = customFieldValueService;
        _currentUserService = currentUserService;
        _printFormService = printFormService;
        _pdfGeneratorService = pdfGeneratorService;
    }

    [HttpPost("{applicationId}/submit")]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [ProducesResponseType(typeof(SubmitApplicationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SubmitApplication(Guid applicationId, CancellationToken cancellationToken, [FromQuery] Guid? confirmedChildProfileId = null)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _lifecycleService.SubmitApplicationAsync(
            applicationId, userId.Value, _currentUserService.IsAdmin, cancellationToken, confirmedChildProfileId);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    /// <summary>Deletes the parent's unsent draft with its data and files ("Začít znovu" in the wizard, B-023).</summary>
    [HttpDelete("{applicationId}")]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteDraft(Guid applicationId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (error, statusCode) = await _draftService.DeleteDraftAsync(
            applicationId, userId.Value, _currentUserService.IsAdmin, cancellationToken);

        if (error is not null)
        {
            return this.ServiceError(error, statusCode);
        }

        return NoContent();
    }

    [AllowTeam]
    [HttpPatch("{applicationId}/status")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Změnit stav přihlášky")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(UpdateApplicationStatusResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateApplicationStatus(
        Guid applicationId,
        [FromBody] UpdateApplicationStatusRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _lifecycleService.UpdateApplicationStatusAsync(
            applicationId, userId.Value, request, isAdmin, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [HttpPost("{applicationId}/cancel")]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [ProducesResponseType(typeof(CancelApplicationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CancelApplication(Guid applicationId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _lifecycleService.CancelApplicationAsync(
            applicationId, userId.Value, _currentUserService.IsAdmin, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [AllowTeam]
    [HttpGet("{applicationId}/documents")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Dokumenty přihlášky a jejich stav")]
    [Authorize]
    [ProducesResponseType(typeof(List<ApplicationDocumentListItemResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetDocuments(Guid applicationId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;
        var userRole = _currentUserService.Role ?? string.Empty;

        var (response, error, statusCode) = await _applicationDocumentService.GetDocumentsAsync(
            applicationId, userId.Value, userRole, isAdmin, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [HttpPost("{applicationId}/documents")]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [ProducesResponseType(typeof(UploadApplicationDocumentResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UploadDocument(
        Guid applicationId,
        [FromForm] Guid requiredDocumentId,
        IFormFile file,
        [FromForm] Guid? draftProfileId,
        [FromForm] bool? draftOnly,
        [FromQuery] DateTime? issuedOn,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            return BadRequest(new { Error = "Nebyl poskytnut žádný soubor." });
        }

        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        using var stream = file.OpenReadStream();
        var (response, error, statusCode) = await _applicationDocumentService.UploadDocumentAsync(
            applicationId,
            userId.Value,
            requiredDocumentId,
            file.FileName,
            stream,
            file.Length,
            _currentUserService.IsAdmin,
            issuedOn,
            cancellationToken, draftProfileId, draftOnly == true);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return StatusCode(201, response);
    }

    /// <summary>
    /// The documents of the parent's earlier applications that can be used again for the required documents of an event (D-140): the same child (the names and the date of birth are the
    /// parent's, in the body: a child's data is not put into an address), the same type, valid for the event. One at most per required document, never the file. It reads, and it is a POST for
    /// the body only.
    /// </summary>
    [HttpPost("reusable-documents")]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [ProducesResponseType(typeof(List<ReusableDocumentResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> FindReusableDocuments([FromBody] FindReusableDocumentsRequest request, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _applicationDocumentService.GetReusableDocumentsAsync(
            userId.Value, _currentUserService.IsAdmin, request.CampId, request.ApplicationId,
            request.ChildFirstName, request.ChildLastName, request.ChildDateOfBirth, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>The documents of the parent's earlier applications that can be used again for the required documents of this application (D-140): the child and the event are the application's own.</summary>
    [HttpGet("{applicationId}/documents/reusable")]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [ProducesResponseType(typeof(List<ReusableDocumentResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetReusableDocumentsOfApplication(Guid applicationId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _applicationDocumentService.GetReusableDocumentsForApplicationAsync(
            applicationId, userId.Value, _currentUserService.IsAdmin, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>
    /// The parent uses a document of an earlier application again (D-140): the file is copied as a new document of this application, which waits for the review like an upload. Only a document of
    /// the same parent account and of the same child (by the saved data of the application) that fits the required document.
    /// </summary>
    [HttpPost("{applicationId}/documents/{requiredDocumentId}/reuse")]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [ProducesResponseType(typeof(UploadApplicationDocumentResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ReuseDocument(
        Guid applicationId,
        Guid requiredDocumentId,
        [FromBody] ReuseDocumentRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _applicationDocumentService.ReuseDocumentAsync(
            applicationId, userId.Value, requiredDocumentId, request.SourceDocumentId, _currentUserService.IsAdmin, cancellationToken, request.DraftProfileId, request.DraftOnly);

        return response is null ? this.ServiceError(error, statusCode) : StatusCode(201, response);
    }

    /// <summary>Removes a document the parent uploaded to an unsent draft, row and file (B-066).</summary>
    [HttpDelete("{applicationId}/documents/{documentId}")]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteDocument(Guid applicationId, Guid documentId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (error, statusCode) = await _applicationDocumentService.DeleteDraftDocumentAsync(
            applicationId, documentId, userId.Value, _currentUserService.IsAdmin, cancellationToken);

        if (error is not null)
        {
            return this.ServiceError(error, statusCode);
        }

        return NoContent();
    }

    /// <summary>
    /// The organizer removes a document he saved in the name of the parent from an e-mail of his mailbox (D-098), row and file, in any state of
    /// the document and without an e-mail; 409 for a document the parent uploaded.
    /// </summary>
    [AllowTeam]
    [HttpDelete("{applicationId}/documents/{documentId}/uploaded-by-organizer")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Smazat dokument nahraný organizací")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteDocumentUploadedByOrganizer(Guid applicationId, Guid documentId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (error, statusCode) = await _applicationDocumentService.DeleteDocumentUploadedOnBehalfAsync(
            applicationId, documentId, userId.Value, _currentUserService.IsAdmin, cancellationToken);

        if (error is not null)
        {
            return this.ServiceError(error, statusCode);
        }

        return NoContent();
    }

    /// <summary>
    /// The organizer fills in, corrects or removes (null) the issue date of an uploaded document (D-138); the validity of the document on the last day of the event follows from it.
    /// </summary>
    [AllowTeam]
    [HttpPut("{applicationId}/documents/{documentId}/issued-on")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Doplnit datum vystavení dokumentu")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(ApplicationDocumentListItemResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SetDocumentIssuedOn(
        Guid applicationId,
        Guid documentId,
        [FromBody] SetDocumentIssuedOnRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _applicationDocumentService.SetIssuedOnAsync(
            applicationId, documentId, userId.Value, request.IssuedOn, _currentUserService.IsAdmin, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    /// <summary>
    /// The organizer records where the paper original of a document is at the entry check (D-141): presented, given back, or not presented (a tick taken back). The times are the server's.
    /// </summary>
    [AllowTeam]
    [HttpPut("{applicationId}/documents/{documentId}/original")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Označit, že originál dokumentu dorazil")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(ApplicationDocumentListItemResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SetDocumentOriginal(
        Guid applicationId,
        Guid documentId,
        [FromBody] SetDocumentOriginalRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _applicationDocumentService.SetOriginalAsync(
            applicationId, documentId, userId.Value, request.State, _currentUserService.IsAdmin, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [AllowTeam]
    [HttpPatch("{applicationId}/documents/{documentId}/review")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Schválit nebo vrátit dokument")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(ReviewDocumentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ReviewDocument(
        Guid applicationId,
        Guid documentId,
        [FromBody] ReviewDocumentRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _applicationDocumentService.ReviewDocumentAsync(
            applicationId, documentId, userId.Value, request, isAdmin, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [AllowTeam]
    [HttpGet("{applicationId}/documents/{documentId}/file")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Soubor dokumentu přihlášky")]
    [ApiKeySensitive]
    [Authorize]
    [ProducesResponseType(typeof(Stream), StatusCodes.Status200OK, "application/pdf", "image/jpeg", "image/png", "application/octet-stream")]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetDocumentFile(Guid applicationId, Guid documentId, CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;
        var userRole = _currentUserService.Role ?? string.Empty;

        var (fileBytes, fileName, contentType, error, statusCode) = await _applicationDocumentService.GetDocumentFileAsync(
            applicationId, documentId, userId.Value, userRole, isAdmin, cancellationToken);

        if (fileBytes is null)
        {
            return this.ServiceError(error, statusCode);
        }

        // Always an attachment (never rendered by the browser); the type comes from the server-side whitelist (B5).
        return File(fileBytes, contentType ?? "application/octet-stream", fileName);
    }

    [HttpPost("{applicationId}/invoices/upload")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Nahrát k přihlášce vlastní fakturu")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(UploadExternalInvoiceResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UploadExternalInvoice(
        Guid applicationId,
        IFormFile file,
        [FromForm] decimal amount,
        [FromForm] DateTime dueDate,
        [FromForm] string? variableSymbol,
        [FromForm] bool replace,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            return BadRequest(new { Error = "Nebyl poskytnut žádný soubor." });
        }

        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        using var stream = file.OpenReadStream();
        var (response, error, statusCode) = await _invoiceIssuingService.UploadExternalInvoiceAsync(
            applicationId,
            userId.Value,
            file.FileName,
            stream,
            file.Length,
            amount,
            dueDate,
            variableSymbol,
            isAdmin,
            replace,
            cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return StatusCode(201, response);
    }

    [AllowTeam]
    [HttpGet("{applicationId}/child")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Údaje dítěte v přihlášce")]
    [Authorize]
    [ProducesResponseType(typeof(GetChildInfoResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetChildInfo(Guid applicationId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;
        var userRole = _currentUserService.Role ?? string.Empty;

        var (response, error, statusCode) = await _childInfoService.GetChildInfoAsync(
            applicationId, userId.Value, userRole, isAdmin, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [HttpPut("{applicationId}/child")]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [ProducesResponseType(typeof(UpsertChildInfoResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpsertChildInfo(
        Guid applicationId,
        [FromBody] UpsertChildInfoRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _childInfoService.UpsertChildInfoAsync(
            applicationId, userId.Value, request, _currentUserService.IsAdmin, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [AllowTeam]
    [HttpGet("{applicationId}/guardians")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Zástupci dítěte v přihlášce")]
    [Authorize]
    [ProducesResponseType(typeof(GetGuardiansResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetGuardians(Guid applicationId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;
        var userRole = _currentUserService.Role ?? string.Empty;

        var (response, error, statusCode) = await _guardianService.GetGuardiansAsync(
            applicationId, userId.Value, userRole, isAdmin, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [HttpPut("{applicationId}/guardians")]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [ProducesResponseType(typeof(UpsertGuardiansResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpsertGuardians(
        Guid applicationId,
        [FromBody] UpsertGuardiansRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        var userEmail = _currentUserService.Email;
        if (userId is null || string.IsNullOrWhiteSpace(userEmail))
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _guardianService.UpsertGuardiansAsync(
            applicationId, userId.Value, userEmail, request, _currentUserService.IsAdmin, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [AllowTeam]
    [HttpGet("{applicationId}/consents")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Souhlasy a poznámka rodiče v přihlášce")]
    [Authorize]
    [ProducesResponseType(typeof(GetConsentsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetConsents(Guid applicationId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;
        var userRole = _currentUserService.Role ?? string.Empty;

        var (response, error, statusCode) = await _consentsService.GetConsentsAsync(
            applicationId, userId.Value, userRole, isAdmin, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [HttpPut("{applicationId}/consents")]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [ProducesResponseType(typeof(UpsertConsentsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpsertConsents(
        Guid applicationId,
        [FromBody] UpsertConsentsRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _consentsService.UpsertConsentsAsync(
            applicationId, userId.Value, request, _currentUserService.IsAdmin, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [HttpPost("{applicationId}/invoices/generate")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Vystavit fakturu k přihlášce")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(GenerateInvoiceResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GenerateInvoice(Guid applicationId, [FromBody] GenerateInvoiceRequest? request, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _invoiceIssuingService.GenerateInvoiceForApplicationAsync(
            applicationId, userId.Value, isAdmin,
            request?.IssueDate, request?.DueDate,
            replace: request?.Replace ?? false, cancellationToken: cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return StatusCode(201, response);
    }

    [HttpPost("{applicationId}/custom-fields/{customFieldId}/file")]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [ProducesResponseType(typeof(UploadCustomFieldFileResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UploadCustomFieldFile(
        Guid applicationId,
        Guid customFieldId,
        IFormFile file,
        [FromForm] Guid? draftProfileId,
        [FromForm] bool? draftOnly,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            return BadRequest(new { Error = "Nebyl poskytnut žádný soubor." });
        }

        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        using var stream = file.OpenReadStream();
        var (response, error, statusCode) = await _customFieldValueService.UploadFileAsync(
            applicationId,
            customFieldId,
            userId.Value,
            file.FileName,
            stream,
            file.Length,
            _currentUserService.IsAdmin,
            cancellationToken, draftProfileId, draftOnly == true);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [AllowTeam]
    [HttpGet("{applicationId}/custom-fields")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Odpovědi na vlastní otázky v přihlášce")]
    [Authorize]
    [ProducesResponseType(typeof(GetApplicationCustomFieldValuesResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetCustomFieldValues(Guid applicationId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;
        var userRole = _currentUserService.Role ?? string.Empty;

        var (response, error, statusCode) = await _customFieldValueService.GetValuesAsync(
            applicationId, userId.Value, userRole, isAdmin, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [AllowTeam]
    [HttpGet("{applicationId}/custom-fields/{customFieldId}/file")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Soubor z odpovědi na vlastní otázku")]
    [ApiKeySensitive]
    [Authorize]
    [ProducesResponseType(typeof(Stream), StatusCodes.Status200OK, "application/octet-stream", "application/pdf", "image/jpeg", "image/png")]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetCustomFieldFile(Guid applicationId, Guid customFieldId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (fileBytes, fileName, contentType, error, statusCode) = await _customFieldValueService.GetFileAsync(
            applicationId, customFieldId, userId.Value, isAdmin, cancellationToken);

        if (fileBytes is null)
        {
            return this.ServiceError(error, statusCode);
        }

        // Parent-supplied content is never rendered by the browser: always a download, never sniffed into an active type
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(fileBytes, contentType ?? "application/octet-stream", fileName);
    }

    [HttpPut("{applicationId}/custom-fields")]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [ProducesResponseType(typeof(UpdateCustomFieldValuesResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateCustomFieldValues(
        Guid applicationId,
        [FromBody] UpdateCustomFieldValuesRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _customFieldValueService.UpdateValuesAsync(
            applicationId, userId.Value, request, _currentUserService.IsAdmin, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [HttpGet("{applicationId}/emails")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "E-maily odeslané k přihlášce")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(List<ApplicationEmailLogResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetApplicationEmails(Guid applicationId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _queryService.GetApplicationEmailLogsAsync(
            applicationId, userId.Value, isAdmin, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [HttpGet("{applicationId}/parent-form")]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType(typeof(ParentApplicationFormResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<IActionResult> GetParentApplicationForm(Guid applicationId, CancellationToken cancellationToken) =>
        ParentFormAsync(applicationId, forPdf: false, cancellationToken);

    [HttpGet("{applicationId}/parent-form/pdf")]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType(typeof(Stream), StatusCodes.Status200OK, "application/pdf")]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<IActionResult> GetParentApplicationFormPdf(Guid applicationId, CancellationToken cancellationToken) =>
        ParentFormAsync(applicationId, forPdf: true, cancellationToken);

    private async Task<IActionResult> ParentFormAsync(Guid applicationId, bool forPdf, CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return Forbid();
        }

        var (data, error, statusCode) = await _printFormService.GetParentFormAsync(
            applicationId, userId, _currentUserService.IsAdmin, forPdf, cancellationToken);
        if (data is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return forPdf
            ? File(_pdfGeneratorService.GenerateParentApplicationFormPdf(data), "application/pdf", "prihlaska.pdf")
            : Ok(data);
    }

    [HttpGet("{applicationId}/print-form")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Přihláška k tisku v PDF")]
    [ApiKeySensitive]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(Stream), StatusCodes.Status200OK, "application/pdf")]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPrintForm(Guid applicationId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (data, error, statusCode) = await _printFormService.GetPrintFormDataAsync(
            applicationId, userId.Value, isAdmin, cancellationToken);

        if (data is null)
        {
            return this.ServiceError(error, statusCode);
        }

        var pdfBytes = _pdfGeneratorService.GeneratePrintFormPdf(data);
        var fileName = $"prihlaska-{data.ChildLastName}-{data.ChildFirstName}.pdf";

        return File(pdfBytes, "application/pdf", fileName);
    }

    [AllowTeam]
    [HttpGet("{applicationId}")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Detail přihlášky")]
    [Authorize]
    [ProducesResponseType(typeof(ApplicationDetailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetApplicationDetail(Guid applicationId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _queryService.GetApplicationDetailAsync(
            applicationId, userId.Value, isAdmin, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }
}
