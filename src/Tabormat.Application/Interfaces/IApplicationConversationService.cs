using Tabormat.Application.Models;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Interfaces;

public interface IApplicationConversationService
{
    Task<(ApplicationConversationResponse? Response, string? Error, int StatusCode)> GetAsync(
        Guid applicationId, Guid userId, bool isAdmin, int? beforeSequence = null, int? afterSequence = null,
        int pageSize = 30, CancellationToken cancellationToken = default);

    Task<(ConversationQueueResponse? Response, string? Error, int StatusCode)> ListAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid? campId = null, ConversationStatus? status = null,
        bool unreadOnly = false, int page = 1, int pageSize = 20, CancellationToken cancellationToken = default);

    Task<(List<ParentConversationUnreadResponse>? Response, string? Error, int StatusCode)> ParentUnreadAsync(
        Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    Task<(ConversationMessageResponse? Response, string? Error, int StatusCode)> SendAsync(
        Guid applicationId, Guid userId, bool isAdmin, SendConversationMessageRequest request,
        IReadOnlyList<AttachmentUpload>? attachments, CancellationToken cancellationToken = default);

    Task<(byte[]? FileBytes, string? FileName, string? ContentType, string? Error, int StatusCode)> GetAttachmentAsync(
        Guid applicationId, Guid messageId, Guid attachmentId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    Task<(string? Error, int StatusCode)> MarkReadAsync(
        Guid applicationId, Guid userId, bool isAdmin, int sequence, CancellationToken cancellationToken = default);

    Task<(string? Error, int StatusCode)> ResolveAsync(
        Guid applicationId, Guid userId, bool isAdmin, int sequence, CancellationToken cancellationToken = default);

    /// <summary>Only the owner's MCP grant creates a draft. Sending it requires the owner to confirm its version in the application.</summary>
    Task<(ConversationDraftResponse? Response, string? Error, int StatusCode)> SaveDraftAsync(
        Guid applicationId, Guid userId, bool isAdmin, int lastSequence, string body, CancellationToken cancellationToken = default);
}
