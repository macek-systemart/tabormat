using Tabormat.Api.ApiKeys;
using Tabormat.Api.Mcp.Proposals;
using Tabormat.Application.Authorization;
using Tabormat.Application.Models;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

/// <summary>Účastníci tábora pro pořadatele: seznam, exporty (CSV, Excel, tiskové přihlášky), hromadná změna stavu a hromadný e-mail.</summary>
/// <remarks>Routy zůstávají pod <c>api/Camps</c> beze změny (kontrakt, D-037); odděleno z <c>CampsController</c> (audit A10).</remarks>
[ApiController]
[Route("api/Camps")]
public class CampParticipantsController : ControllerBase
{
    private readonly IApplicationLifecycleService _lifecycleService;
    private readonly IParticipantQueryService _queryService;
    private readonly IParticipantExportService _exportService;
    private readonly IBulkEmailService _bulkEmailService;
    private readonly ICurrentUserService _currentUserService;
    private readonly McpProposalService _proposals;

    public CampParticipantsController(
        IApplicationLifecycleService lifecycleService,
        IParticipantQueryService queryService,
        IParticipantExportService exportService,
        IBulkEmailService bulkEmailService,
        ICurrentUserService currentUserService,
        McpProposalService proposals)
    {
        _lifecycleService = lifecycleService;
        _queryService = queryService;
        _exportService = exportService;
        _bulkEmailService = bulkEmailService;
        _currentUserService = currentUserService;
        _proposals = proposals;
    }

    [AllowTeam]
    [HttpGet("{campId}/participants")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Přihlášky akce s filtrem a stránkováním")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(PaginatedResponse<ParticipantListItemResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetParticipants(
        Guid campId,
        [FromQuery] string? status = null,
        [FromQuery] DateTime? submittedFrom = null,
        [FromQuery] DateTime? submittedTo = null,
        [FromQuery] int? minAge = null,
        [FromQuery] int? maxAge = null,
        [FromQuery] bool? isPaid = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string sortBy = "createdAt",
        CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _queryService.GetParticipantsByCampIdAsync(
            campId, userId.Value, isAdmin, status, submittedFrom, submittedTo, minAge, maxAge, isPaid, page, pageSize, sortBy, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [HttpGet("{campId}/participants/export")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Export přihlášek do CSV")]
    [ApiKeySensitive]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(Stream), StatusCodes.Status200OK, "text/csv")]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ExportParticipants(
        Guid campId,
        [FromQuery] string? status = null,
        [FromQuery] DateTime? submittedFrom = null,
        [FromQuery] DateTime? submittedTo = null,
        [FromQuery] string sortBy = "createdAt",
        CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (csvData, error, statusCode) = await _exportService.ExportParticipantsCsvAsync(
            campId, userId.Value, isAdmin, status, submittedFrom, submittedTo, sortBy, cancellationToken: cancellationToken);

        if (csvData is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return File(csvData, "text/csv", "participants.csv");
    }

    [HttpGet("{campId}/participants/export-excel")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Export přihlášek do Excelu")]
    [ApiKeySensitive]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(Stream), StatusCodes.Status200OK, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet")]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ExportParticipantsExcel(
        Guid campId,
        [FromQuery] string? status = null,
        [FromQuery] DateTime? submittedFrom = null,
        [FromQuery] DateTime? submittedTo = null,
        [FromQuery] string sortBy = "createdAt",
        CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (excelData, error, statusCode) = await _exportService.ExportParticipantsExcelAsync(
            campId, userId.Value, isAdmin, status, submittedFrom, submittedTo, sortBy, cancellationToken: cancellationToken);

        if (excelData is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return File(excelData, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "participants.xlsx");
    }

    [HttpPost("{campId}/participants/export-selected")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Export vybraných přihlášek do CSV")]
    [ApiKeySensitive]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(Stream), StatusCodes.Status200OK, "text/csv")]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ExportSelectedParticipantsCsv(
        Guid campId,
        [FromBody] ExportPrintFormsRequest request,
        CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (csvData, error, statusCode) = await _exportService.ExportParticipantsCsvAsync(
            campId, userId.Value, isAdmin, null, null, null, "createdAt",
            applicationIds: request.ApplicationIds, cancellationToken: cancellationToken);

        if (csvData is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return File(csvData, "text/csv", "participants.csv");
    }

    [HttpPost("{campId}/participants/export-selected-excel")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Export vybraných přihlášek do Excelu")]
    [ApiKeySensitive]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(Stream), StatusCodes.Status200OK, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet")]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ExportSelectedParticipantsExcel(
        Guid campId,
        [FromBody] ExportPrintFormsRequest request,
        CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (excelData, error, statusCode) = await _exportService.ExportParticipantsExcelAsync(
            campId, userId.Value, isAdmin, null, null, null, "createdAt",
            applicationIds: request.ApplicationIds, cancellationToken: cancellationToken);

        if (excelData is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return File(excelData, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "participants.xlsx");
    }

    [HttpPost("{campId}/participants/export-print-forms")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Vybrané přihlášky k tisku v ZIP")]
    [ApiKeySensitive]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(Stream), StatusCodes.Status200OK, "application/zip")]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ExportPrintForms(
        Guid campId,
        [FromBody] ExportPrintFormsRequest request,
        CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (zipData, error, statusCode) = await _exportService.ExportPrintFormsZipAsync(
            campId, userId.Value, isAdmin, request.ApplicationIds, cancellationToken);

        if (zipData is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return File(zipData, "application/zip", "prihlasky.zip");
    }

    [AllowTeam]
    [HttpPost("{campId}/participants/bulk-status")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Změnit stav více přihlášek")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(BulkStatusChangeResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> BulkChangeStatus(
        Guid campId,
        [FromBody] BulkStatusChangeRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _lifecycleService.BulkChangeStatusAsync(
            campId, userId.Value, isAdmin, request, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [AllowTeam]
    [HttpPost("{campId}/participants/bulk-email")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Poslat hromadný e-mail rodičům")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(typeof(BulkEmailResponse), StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [RequestSizeLimit(BulkEmailAttachments.MaxTotalSize + 1024 * 1024)] // 9 MB to account for form fields
    public async Task<IActionResult> BulkSendEmail(
        Guid campId,
        [FromForm] BulkEmailRequest request,
        [FromForm] IFormFileCollection? attachments,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        // Count and total size limits before the camp is touched
        var uploads = attachments?
            .Select(f => new AttachmentUpload(f.FileName, f.ContentType, f.Length, f.OpenReadStream))
            .ToList();
        var attachmentError = BulkEmailAttachments.Validate(uploads);
        if (attachmentError is not null)
        {
            return BadRequest(new { Error = attachmentError });
        }

        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var emailAttachments = await BulkEmailAttachments.ToEmailAttachmentsAsync(uploads, cancellationToken);

        // The send of a draft of an AI assistant (D-126): the draft is taken before anything is sent (a second click sends nothing) and given back when the send fails.
        if (request.ProposalId is { } proposalId)
        {
            var (draftError, draftStatus) = await _proposals.ClaimBulkEmailDraftAsync(proposalId, campId, userId.Value, cancellationToken);
            if (draftError is not null)
            {
                return this.ServiceError(draftError, draftStatus);
            }
        }

        try
        {
            var (response, error, statusCode) = await _bulkEmailService.BulkSendEmailAsync(
                campId, userId.Value, isAdmin, request, emailAttachments, cancellationToken);

            if (response is null)
            {
                await ReleaseDraftAsync(request.ProposalId);
                return this.ServiceError(error, statusCode);
            }

            return StatusCode(202, response);
        }
        catch
        {
            await ReleaseDraftAsync(request.ProposalId);
            throw;
        }
    }

    private Task ReleaseDraftAsync(Guid? proposalId) =>
        proposalId is { } id ? _proposals.ReleaseBulkEmailDraftAsync(id, CancellationToken.None) : Task.CompletedTask;

    /// <summary>The applications of the event among the selected ones, as the form of the bulk e-mail offers them for the preview, and how many e-mails they make (D-126); sends nothing.</summary>
    [AllowTeam]
    [HttpPost("{campId}/participants/bulk-email/recipients")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Příjemci hromadného e-mailu, nic se neodešle")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(BulkEmailRecipientsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ListBulkEmailRecipients(
        Guid campId,
        [FromBody] BulkEmailRecipientsRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _bulkEmailService.ListRecipientsAsync(
            campId, userId.Value, _currentUserService.IsAdmin, request.ApplicationIds, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>What the urge of a missing document would do (W1, D-142): who gets the e-mail, how many e-mails it makes and what the first parent would read; sends nothing.</summary>
    [AllowTeam]
    [HttpGet("{campId}/participants/missing-documents-reminder")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Kdo dostane upomínku chybějících dokumentů")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(MissingDocumentsReminderPreviewResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> PreviewMissingDocumentsReminder(
        Guid campId,
        [FromQuery] Guid? requiredDocumentId,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _bulkEmailService.PreviewMissingDocumentsReminderAsync(
            campId, userId.Value, _currentUserService.IsAdmin, requiredDocumentId, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>
    /// Urges the parents of the applications that miss a document with the e-mail <c>document_missing_reminder</c> of the event (W1, D-142). The text is the template, the recipients are chosen by the
    /// server, only the document is chosen here; the organizer sends it (D-017).
    /// </summary>
    [AllowTeam]
    [HttpPost("{campId}/participants/missing-documents-reminder")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Poslat upomínku chybějících dokumentů")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(BulkEmailResponse), StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SendMissingDocumentsReminder(
        Guid campId,
        [FromBody] MissingDocumentsReminderRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _bulkEmailService.SendMissingDocumentsReminderAsync(
            campId, userId.Value, _currentUserService.IsAdmin, request.RequiredDocumentId, null, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : StatusCode(202, response);
    }

    /// <summary>What the parent of one application would get of a text with variables (D-125); sends nothing.</summary>
    [AllowTeam]
    [HttpPost("{campId}/participants/bulk-email/preview")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Náhled hromadného e-mailu, nic se neodešle")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(BulkEmailPreviewResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> PreviewBulkEmail(
        Guid campId,
        [FromBody] BulkEmailPreviewRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _bulkEmailService.PreviewAsync(
            campId, userId.Value, _currentUserService.IsAdmin, request, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }
}
