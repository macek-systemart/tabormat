using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Tabormat.Api.ApiKeys;
using Tabormat.Api.Mcp;
using Tabormat.Api.RateLimiting;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

/// <summary>
/// The mailbox of an organizer (E3, D-098): the mail that came to his addresses. Only the owner gets in; <b>the admin is refused with 403 on every
/// endpoint here</b>. A message of another organizer is 404.
/// </summary>
[ApiController]
[Route("api/organizers/{organizerId:guid}/inbox")]
[Authorize(Policy = PolicyNames.RequireOrganizer)]
public class InboxController : ControllerBase
{
    private readonly IInboxService _inbox;
    private readonly IMailThreadService _threads;
    private readonly IInboxAttachmentSaveService _attachmentSaver;
    private readonly IInboxReplyService _replies;
    private readonly IInboxReplyDraftService _drafts;
    private readonly ICurrentUserService _currentUserService;
    private readonly InboxReplyBudget _replyBudget;

    public InboxController(
        IInboxService inbox, IMailThreadService threads, IInboxAttachmentSaveService attachmentSaver, IInboxReplyService replies, IInboxReplyDraftService drafts, ICurrentUserService currentUserService,
        InboxReplyBudget replyBudget)
    {
        _inbox = inbox;
        _threads = threads;
        _attachmentSaver = attachmentSaver;
        _replies = replies;
        _drafts = drafts;
        _currentUserService = currentUserService;
        _replyBudget = replyBudget;
    }

    /// <summary>
    /// The e-mails of the mailbox, newest first. Without <c>archived</c> the mailbox, with it the archive. <c>unassigned</c>: assigned neither to
    /// an application nor to a camp. <c>search</c> looks into the subject and the sender, without regard to case and diacritics.
    /// </summary>
    [HttpGet]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Přijaté e-maily")]
    [ProducesResponseType(typeof(PaginatedResponse<InboxListItemResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ListInbox(
        Guid organizerId,
        [FromQuery] Guid? campId,
        [FromQuery] Guid? applicationId,
        [FromQuery] bool unassigned,
        [FromQuery] bool unread,
        [FromQuery] bool archived,
        [FromQuery] string? search,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        if (_currentUserService.UserId is not { } userId)
            return Forbid();

        var filter = new InboxFilter(campId, applicationId, unassigned, unread, archived, search);
        var (response, error, statusCode) = await _inbox.ListAsync(
            organizerId, userId, _currentUserService.IsAdmin, filter, page, pageSize, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>
    /// The mailbox by conversations, the one with the newest message (received or sent) first: the threads of the e-mails <c>GET inbox</c> shows with the same filters. The messages of a thread
    /// are found by their headers (<c>Message-ID</c>, <c>In-Reply-To</c>, <c>References</c>), never by the subject.
    /// </summary>
    [HttpGet("threads")]
    [ProducesResponseType(typeof(PaginatedResponse<MailThreadSummaryResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ListInboxThreads(
        Guid organizerId,
        [FromQuery] Guid? campId,
        [FromQuery] Guid? applicationId,
        [FromQuery] bool unassigned,
        [FromQuery] bool unread,
        [FromQuery] bool archived,
        [FromQuery] string? search,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        if (_currentUserService.UserId is not { } userId)
            return Forbid();

        var filter = new InboxFilter(campId, applicationId, unassigned, unread, archived, search);
        var (response, error, statusCode) = await _threads.ListInboxThreadsAsync(
            organizerId, userId, _currentUserService.IsAdmin, filter, page, pageSize, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>
    /// One conversation with a page of its messages, the newest first: the received ones, the answers sent from the mailbox and the e-mails sent about applications, also a conversation that has
    /// only sent ones. It does not mark anything as read.
    /// </summary>
    [HttpGet("threads/{threadId:guid}")]
    [ProducesResponseType(typeof(MailThreadResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetInboxThread(
        Guid organizerId, Guid threadId, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken cancellationToken = default)
    {
        if (_currentUserService.UserId is not { } userId)
            return Forbid();

        var (response, error, statusCode) = await _threads.GetInboxThreadAsync(
            organizerId, userId, _currentUserService.IsAdmin, threadId, page, pageSize, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>
    /// The number of e-mails not read and not archived: the badge of the menu. With <c>campId</c> only those assigned to that camp (the link "Pošta akce"
    /// of its overview); a camp that is not the organizer's counts nothing.
    /// </summary>
    [HttpGet("unread-count")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Počet nepřečtených e-mailů")]
    [ProducesResponseType(typeof(InboxUnreadCountResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetInboxUnreadCount(Guid organizerId, [FromQuery] Guid? campId, CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
            return Forbid();

        var (response, error, statusCode) = await _inbox.GetUnreadCountAsync(organizerId, userId, _currentUserService.IsAdmin, campId, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>
    /// One action over several e-mails: read, unread, archive, unarchive, delete or spam (delete and spam delete at once, with the raw files, and cannot be
    /// taken back). At most 100 identifiers (more is 400). An identifier that is not an e-mail of this organizer is skipped, not refused: the answer counts
    /// the e-mails touched.
    /// </summary>
    [HttpPost("bulk")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Změnit stav více přijatých e-mailů")]
    [ProducesResponseType(typeof(InboxBulkResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> BulkUpdateInboxMessages(Guid organizerId, [FromBody] InboxBulkRequest request, CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
            return Forbid();

        var (response, error, statusCode) = await _inbox.BulkAsync(organizerId, userId, _currentUserService.IsAdmin, request, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>
    /// Marks every unread e-mail that the list would show with the same filters (<c>campId</c>, <c>applicationId</c>, <c>unassigned</c>, <c>archived</c>,
    /// <c>search</c>) as read, not only the page that is on the screen. The answer counts the e-mails marked.
    /// </summary>
    [HttpPost("mark-all-read")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Označit přijaté e-maily jako přečtené")]
    [ProducesResponseType(typeof(InboxBulkResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> MarkAllInboxMessagesRead(Guid organizerId, [FromBody] InboxMarkAllReadRequest request, CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
            return Forbid();

        var (response, error, statusCode) = await _inbox.MarkAllReadAsync(organizerId, userId, _currentUserService.IsAdmin, request, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>
    /// One e-mail: headers, the text, the HTML as <c>EmailHtml.SanitizeInbound</c> leaves it (for a sandboxed frame), the attachments, the check of
    /// the sender and the applications the sender is the parent or a guardian of. It does not mark the e-mail as read (PATCH does).
    /// </summary>
    [HttpGet("{emailId:guid}")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Detail přijatého e-mailu")]
    [ProducesResponseType(typeof(InboxMessageDetailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetInboxMessage(Guid organizerId, Guid emailId, CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
            return Forbid();

        var (response, error, statusCode) = await _inbox.GetAsync(organizerId, userId, _currentUserService.IsAdmin, emailId, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(ForCaller(response));
    }

    /// <summary>
    /// Read, archive, spam: a member that is missing stays as it is. <c>isSpam: true</c> deletes the e-mail at once (the answer has
    /// <c>deleted: true</c>), <c>isSpam: false</c> is 400.
    /// </summary>
    [HttpPatch("{emailId:guid}")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Změnit stav přijatého e-mailu")]
    [ProducesResponseType(typeof(InboxMessageStateResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateInboxMessage(Guid organizerId, Guid emailId, [FromBody] UpdateInboxMessageRequest request, CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
            return Forbid();

        var (response, error, statusCode) = await _inbox.UpdateAsync(
            organizerId, userId, _currentUserService.IsAdmin, emailId, request, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>
    /// Assigns the e-mail to an application (its camp follows), to a camp only, or to nothing (both null). The application must be a submitted one of
    /// this organizer: another one is 404; 400 when it is not of the given camp. Returns the e-mail as the detail does.
    /// </summary>
    [HttpPut("{emailId:guid}/assignment")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Přiřadit e-mail k přihlášce nebo akci")]
    [ProducesResponseType(typeof(InboxMessageDetailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AssignInboxMessage(Guid organizerId, Guid emailId, [FromBody] AssignInboxMessageRequest request, CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
            return Forbid();

        var (response, error, statusCode) = await _inbox.AssignAsync(
            organizerId, userId, _currentUserService.IsAdmin, emailId, request, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(ForCaller(response));
    }

    /// <summary>
    /// The applications the picker of the assignment offers: without <c>search</c> those the sender is the parent or a guardian of (and the one the
    /// e-mail is assigned to), with it those that match the child, the first guardian or the parent. At most 20.
    /// </summary>
    [HttpGet("{emailId:guid}/application-candidates")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Přihlášky, ke kterým e-mail může patřit")]
    [ProducesResponseType(typeof(List<InboxApplicationCandidateResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> FindInboxApplicationCandidates(Guid organizerId, Guid emailId, [FromQuery] string? search, CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
            return Forbid();

        var (response, error, statusCode) = await _inbox.FindApplicationCandidatesAsync(
            organizerId, userId, _currentUserService.IsAdmin, emailId, search, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>
    /// An attachment as a download: decoded from the raw message, always <c>Content-Disposition: attachment</c> and <c>nosniff</c>, under a safe
    /// name; a type a browser would run or render as a page goes out as <c>application/octet-stream</c>.
    /// </summary>
    [HttpGet("{emailId:guid}/attachments/{attachmentId:guid}")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Příloha přijatého e-mailu")]
    [ApiKeySensitive]
    [EnableRateLimiting(InboxRateLimits.Download)]
    [ProducesResponseType(typeof(Stream), StatusCodes.Status200OK, "application/octet-stream")]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> DownloadInboxAttachment(Guid organizerId, Guid emailId, Guid attachmentId, CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
            return Forbid();

        var (download, error, statusCode) = await _inbox.GetAttachmentAsync(
            organizerId, userId, _currentUserService.IsAdmin, emailId, attachmentId, cancellationToken);

        return AsDownload(download, error, statusCode);
    }

    /// <summary>
    /// Saves the attachment as the file of a required document of the application, in the name of the parent: the same checks as the parent's
    /// upload (type, size, content, a missing or rejected document). With <c>approve</c> the document is approved at once and the parent gets the
    /// e-mail about it, which only a sender who is the parent or a guardian of the application allows (400 otherwise). Another sender only gets
    /// a <c>Warning</c>.
    /// </summary>
    [HttpPost("{emailId:guid}/attachments/{attachmentId:guid}/save-as-document")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Uložit přílohu e-mailu jako dokument přihlášky")]
    [EnableRateLimiting(InboxRateLimits.Download)]
    [ProducesResponseType(typeof(SaveInboxAttachmentAsDocumentResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> SaveInboxAttachmentAsDocument(
        Guid organizerId, Guid emailId, Guid attachmentId, [FromBody] SaveInboxAttachmentAsDocumentRequest request, CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
            return Forbid();

        var (response, error, statusCode) = await _attachmentSaver.SaveAsDocumentAsync(
            organizerId, userId, _currentUserService.IsAdmin, emailId, attachmentId, request, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : StatusCode(StatusCodes.Status201Created, response);
    }

    /// <summary>Saves the attachment among the "Další soubory" of the application (types of a file custom field, 20 MB, the content has to match the type).</summary>
    [HttpPost("{emailId:guid}/attachments/{attachmentId:guid}/save-as-file")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Uložit přílohu e-mailu k souborům přihlášky")]
    [EnableRateLimiting(InboxRateLimits.Download)]
    [ProducesResponseType(typeof(ApplicationFileResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> SaveInboxAttachmentAsFile(
        Guid organizerId, Guid emailId, Guid attachmentId, [FromBody] SaveInboxAttachmentAsFileRequest request, CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
            return Forbid();

        var (response, error, statusCode) = await _attachmentSaver.SaveAsFileAsync(
            organizerId, userId, _currentUserService.IsAdmin, emailId, attachmentId, request, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : StatusCode(StatusCodes.Status201Created, response);
    }

    /// <summary>
    /// Answers the sender of the e-mail (multipart form: <c>Body</c> and up to 10 <c>attachments</c> of 8 MB together, the limits of the bulk e-mail).
    /// The answer leaves from the organizer's address (or his own server) with <c>In-Reply-To</c> and <c>References</c> of the e-mail answered, and when
    /// the e-mail is assigned to an application it is also a line of its history of e-mails. 202: the answer is queued. An automatic message is 400.
    /// </summary>
    [HttpPost("{emailId:guid}/reply")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Odpovědět na přijatý e-mail")]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(typeof(InboxReplyResponse), StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [RequestSizeLimit(BulkEmailAttachments.MaxTotalSize + 1024 * 1024)] // 9 MB to account for form fields
    public async Task<IActionResult> ReplyToInboxMessage(
        Guid organizerId, Guid emailId, [FromForm] InboxReplyRequest request, [FromForm] IFormFileCollection? attachments, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        // The count and the size before anything is read, as for the bulk e-mail
        var uploads = attachments?
            .Select(f => new AttachmentUpload(f.FileName, f.ContentType, f.Length, f.OpenReadStream))
            .ToList();
        var attachmentError = BulkEmailAttachments.Validate(uploads);
        if (attachmentError is not null)
            return BadRequest(new { Error = attachmentError });

        if (_currentUserService.UserId is not { } userId)
            return Forbid();

        // The hourly limit of replies is the user's (D-120, R7). The MCP tool does not send, it saves a draft that is sent here by a click, so only this endpoint asks the counter.
        if (!_replyBudget.TryAcquire(userId, out var retryAfter))
        {
            Response.Headers.RetryAfter = Math.Ceiling(retryAfter.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
            return StatusCode(StatusCodes.Status429TooManyRequests, new { Error = InboxRateLimits.ReplyError });
        }

        var emailAttachments = await BulkEmailAttachments.ToEmailAttachmentsAsync(uploads, cancellationToken);
        var (response, error, statusCode) = await _replies.ReplyAsync(
            organizerId, userId, _currentUserService.IsAdmin, emailId, request, emailAttachments, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : StatusCode(StatusCodes.Status202Accepted, response);
    }

    /// <summary>The raw message as a <c>.eml</c> download ("show the source").</summary>
    [HttpGet("{emailId:guid}/source")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Zdroj přijatého e-mailu (EML)")]
    [ApiKeySensitive]
    [EnableRateLimiting(InboxRateLimits.Download)]
    [ProducesResponseType(typeof(Stream), StatusCodes.Status200OK, "message/rfc822")]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DownloadInboxSource(Guid organizerId, Guid emailId, CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
            return Forbid();

        var (download, error, statusCode) = await _inbox.GetSourceAsync(organizerId, userId, _currentUserService.IsAdmin, emailId, cancellationToken);
        return AsDownload(download, error, statusCode);
    }

    /// <summary>Deletes the e-mail with its attachments and its raw file; it cannot be taken back.</summary>
    [HttpDelete("{emailId:guid}")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Smazat přijatý e-mail")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteInboxMessage(Guid organizerId, Guid emailId, CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
            return Forbid();

        var (error, statusCode) = await _inbox.DeleteAsync(organizerId, userId, _currentUserService.IsAdmin, emailId, cancellationToken);
        return statusCode == StatusCodes.Status204NoContent ? NoContent() : this.ServiceError(error, statusCode);
    }

    /// <summary>
    /// Discards the reply an AI assistant wrote for the e-mail and the organizer did not want (D-120); 404 when there is none. A draft is sent through the ordinary reply, which
    /// removes it, so there is no endpoint that sends a draft; the assistant writes drafts through its tool, so there is none that writes one either.
    /// </summary>
    [HttpDelete("{emailId:guid}/reply-draft")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Zahodit koncept odpovědi od AI")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DiscardInboxReplyDraft(Guid organizerId, Guid emailId, CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
            return Forbid();

        var (error, statusCode) = await _drafts.DiscardAsync(organizerId, userId, _currentUserService.IsAdmin, emailId, cancellationToken);
        return statusCode == StatusCodes.Status204NoContent ? NoContent() : this.ServiceError(error, statusCode);
    }

    private IActionResult AsDownload(InboxDownload? download, string? error, int statusCode)
    {
        if (download is null)
            return this.ServiceError(error, statusCode);

        // What the sender sent is never shown by the browser: it is saved, and not guessed to be something else.
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(download.Content, download.ContentType, download.FileName);
    }

    /// <summary>A key without the sensitive data does not get the HTML of an e-mail (<see cref="SensitiveDataAttribute"/>): of a message that has nothing else it reads the text, like the AI assistant.</summary>
    private InboxMessageDetailResponse ForCaller(InboxMessageDetailResponse message)
    {
        if (ApiKeyAuth.HidesSensitiveData(User) && string.IsNullOrWhiteSpace(message.TextBody))
        {
            message.TextBody = McpUntrusted.HtmlToText(message.SafeHtml);
        }

        return message;
    }
}
