using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The quick replies of an organizer (D-125): a plain text with variables he inserts into an answer from the mailbox, into a bulk e-mail or into a draft of an assistant. The REST API of the
/// settings and the tools of the AI assistant use this one service. A reply is the organizer's own and never reaches a parent by itself: it is inserted into a text a person sends.
/// </summary>
public interface IReplySnippetService
{
    /// <summary>The replies in the order the organizer keeps them and the suggested ones he has not added (a suggestion with the name of one he has is not offered again).</summary>
    Task<(ReplySnippetListResponse? Response, string? Error, int StatusCode)> ListAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    /// <summary>Adds a reply at the end. <paramref name="aiClientName"/> is the connected AI application that writes it, null for a person.</summary>
    Task<(ReplySnippetResponse? Response, string? Error, int StatusCode)> CreateAsync(
        Guid organizerId, Guid userId, bool isAdmin, string name, string body, string? aiClientName, CancellationToken cancellationToken = default);

    /// <summary>Changes the name, the text or both (null keeps what it is). The mark of an AI application is set to <paramref name="aiClientName"/>: a person saving it clears it.</summary>
    Task<(ReplySnippetResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid organizerId, Guid snippetId, Guid userId, bool isAdmin, string? name, string? body, string? aiClientName, CancellationToken cancellationToken = default);

    Task<(bool Deleted, string? Error, int StatusCode)> DeleteAsync(
        Guid organizerId, Guid snippetId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    /// <summary>Sets the order: the ids must be exactly the replies of the organizer.</summary>
    Task<(ReplySnippetListResponse? Response, string? Error, int StatusCode)> ReorderAsync(
        Guid organizerId, Guid userId, bool isAdmin, IReadOnlyList<Guid> ids, CancellationToken cancellationToken = default);

    /// <summary>
    /// The text of the reply with the variables of one application filled in (the child, the guardian, the event, what is missing, the link), for the editor of an answer; a variable
    /// that cannot be filled in stays in the text for the person to see. Without an application the text is returned as it is.
    /// </summary>
    Task<(RenderedReplySnippetResponse? Response, string? Error, int StatusCode)> RenderAsync(
        Guid organizerId, Guid snippetId, Guid? applicationId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);
}
