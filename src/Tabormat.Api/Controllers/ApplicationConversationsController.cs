using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Tabormat.Api.RateLimiting;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class ApplicationConversationsController(IApplicationConversationService conversations, ICurrentUserService currentUser) : ControllerBase
{
    private const string Thread = "api/applications/{applicationId:guid}/conversation";

    [AllowTeam]
    [HttpGet(Thread)]
    [Authorize]
    [ProducesResponseType(typeof(ApplicationConversationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetApplicationConversation(Guid applicationId, [FromQuery] int? beforeSequence = null,
        [FromQuery] int? afterSequence = null, [FromQuery] int pageSize = 30, CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } userId) return Forbid();
        var (response, error, status) = await conversations.GetAsync(applicationId, userId, currentUser.IsAdmin, beforeSequence, afterSequence, pageSize, cancellationToken);
        return response is null ? this.ServiceError(error, status) : Ok(response);
    }

    [AllowTeam]
    [HttpGet("api/organizers/{organizerId:guid}/conversations")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(ConversationQueueResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ListApplicationConversations(Guid organizerId, [FromQuery] Guid? campId = null,
        [FromQuery] ConversationStatus? status = null, [FromQuery] bool unreadOnly = false,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } userId) return Forbid();
        var (response, error, code) = await conversations.ListAsync(organizerId, userId, currentUser.IsAdmin, campId, status, unreadOnly, page, pageSize, cancellationToken);
        return response is null ? this.ServiceError(error, code) : Ok(response);
    }

    [HttpGet("api/applications/conversations/unread")]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [ProducesResponseType(typeof(List<ParentConversationUnreadResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetParentConversationUnread(CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId) return Forbid();
        var (response, error, status) = await conversations.ParentUnreadAsync(userId, currentUser.IsAdmin, cancellationToken);
        return response is null ? this.ServiceError(error, status) : Ok(response);
    }

    [AllowTeam]
    [HttpPost(Thread + "/messages")]
    [Authorize]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(ConversationLimits.MaxTotalBytes + 1024 * 1024)]
    [EnableRateLimiting(ConversationRateLimits.Send)]
    [ProducesResponseType(typeof(ConversationMessageResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> SendConversationMessage(Guid applicationId, [FromForm] SendConversationMessageRequest request,
        [FromForm] IFormFileCollection? attachments, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId) return Forbid();
        var uploads = attachments?.Select(f => new AttachmentUpload(f.FileName, f.ContentType, f.Length, f.OpenReadStream)).ToList();
        var (response, error, status) = await conversations.SendAsync(applicationId, userId, currentUser.IsAdmin, request, uploads, cancellationToken);
        return response is null ? this.ServiceError(error, status) : Ok(response);
    }

    [AllowTeam]
    [HttpGet(Thread + "/messages/{messageId:guid}/attachments/{attachmentId:guid}")]
    [Authorize]
    [EnableRateLimiting(ConversationRateLimits.Download)]
    [ProducesResponseType(typeof(Stream), StatusCodes.Status200OK, "application/octet-stream")]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetConversationAttachment(Guid applicationId, Guid messageId, Guid attachmentId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId) return Forbid();
        var (bytes, name, type, error, status) = await conversations.GetAttachmentAsync(applicationId, messageId, attachmentId, userId, currentUser.IsAdmin, cancellationToken);
        if (bytes is null) return this.ServiceError(error, status);
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(bytes, type ?? "application/octet-stream", name);
    }

    [AllowTeam]
    [HttpPost(Thread + "/read")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> MarkConversationRead(Guid applicationId, [FromBody] ConversationPositionRequest request, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId) return Forbid();
        var (error, status) = await conversations.MarkReadAsync(applicationId, userId, currentUser.IsAdmin, request.Sequence, cancellationToken);
        return status == 204 ? NoContent() : this.ServiceError(error, status);
    }

    [AllowTeam]
    [HttpPost(Thread + "/resolve")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ResolveConversation(Guid applicationId, [FromBody] ConversationPositionRequest request, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId) return Forbid();
        var (error, status) = await conversations.ResolveAsync(applicationId, userId, currentUser.IsAdmin, request.Sequence, cancellationToken);
        return status == 204 ? NoContent() : this.ServiceError(error, status);
    }
}
