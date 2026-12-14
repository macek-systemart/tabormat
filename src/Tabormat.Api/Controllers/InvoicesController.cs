using Tabormat.Application.Authorization;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Tabormat.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class InvoicesController : ControllerBase
{
    private readonly IInvoiceQueryService _invoiceQueryService;
    private readonly IInvoiceDeliveryService _invoiceDeliveryService;
    private readonly IInvoicePaymentService _invoicePaymentService;
    private readonly ICurrentUserService _currentUserService;

    public InvoicesController(
        IInvoiceQueryService invoiceQueryService,
        IInvoiceDeliveryService invoiceDeliveryService,
        IInvoicePaymentService invoicePaymentService,
        ICurrentUserService currentUserService)
    {
        _invoiceQueryService = invoiceQueryService;
        _invoiceDeliveryService = invoiceDeliveryService;
        _invoicePaymentService = invoicePaymentService;
        _currentUserService = currentUserService;
    }

    [HttpGet("{invoiceId}")]
    [Authorize]
    [ProducesResponseType(typeof(InvoiceDetailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetInvoiceDetail(
        Guid invoiceId,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _invoiceQueryService.GetInvoiceDetailAsync(
            invoiceId,
            userId.Value,
            isAdmin,
            cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [HttpGet("{invoiceId}/file")]
    [Authorize]
    [ProducesResponseType(typeof(Stream), StatusCodes.Status200OK, "application/pdf")]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DownloadInvoiceFile(
        Guid invoiceId,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (fileBytes, fileName, error, statusCode) = await _invoiceQueryService.GetInvoiceFileAsync(
            invoiceId,
            userId.Value,
            isAdmin,
            cancellationToken);

        if (fileBytes is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return File(fileBytes, "application/pdf", fileName);
    }

    [HttpGet("{invoiceId}/qr")]
    [Authorize]
    [ProducesResponseType(typeof(Stream), StatusCodes.Status200OK, "image/png")]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetInvoiceQrCode(
        Guid invoiceId,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (qrBytes, error, statusCode) = await _invoiceQueryService.GetInvoiceQrCodeAsync(
            invoiceId,
            userId.Value,
            isAdmin,
            cancellationToken);

        if (qrBytes is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return File(qrBytes, "image/png", "qr-code.png");
    }

    [HttpPost("send-bulk")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(BulkSendInvoiceResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> BulkSendInvoices(
        [FromBody] BulkSendInvoiceRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _invoiceDeliveryService.BulkSendInvoicesAsync(
            userId.Value,
            isAdmin,
            request,
            cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [HttpPost("{invoiceId}/send")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(SendInvoiceResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SendInvoice(
        Guid invoiceId,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _invoiceDeliveryService.SendInvoiceAsync(
            invoiceId,
            userId.Value,
            isAdmin,
            cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [HttpPost("{invoiceId}/payments")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(RecordPaymentResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RecordPayment(
        Guid invoiceId,
        [FromBody] RecordPaymentRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _invoicePaymentService.RecordManualPaymentAsync(
            invoiceId,
            userId.Value,
            request.Amount,
            request.PaidAt,
            isAdmin,
            cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return StatusCode(201, response);
    }

    [HttpPost("{invoiceId}/send-reminder")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(SendInvoiceResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SendReminder(
        Guid invoiceId,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _invoiceDeliveryService.SendReminderAsync(
            invoiceId,
            userId.Value,
            isAdmin,
            cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [HttpPost("{invoiceId}/cancel")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(CancelInvoiceResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CancelInvoice(
        Guid invoiceId,
        [FromBody] CancelInvoiceRequest? request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _invoicePaymentService.CancelInvoiceAsync(
            invoiceId,
            userId.Value,
            request?.CancelReason,
            isAdmin,
            cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [HttpPost("{invoiceId}/refund")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(RefundPaymentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RefundPayment(
        Guid invoiceId,
        [FromBody] RefundPaymentRequest? request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _invoicePaymentService.RefundPaymentAsync(
            invoiceId,
            userId.Value,
            request?.RefundReason,
            isAdmin,
            request?.PaymentId,
            cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }
}
