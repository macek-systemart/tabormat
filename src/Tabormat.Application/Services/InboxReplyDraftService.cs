using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IInboxReplyDraftService"/>
public class InboxReplyDraftService(IOrganizerRepository organizers, IInboxRepository inbox, TimeProvider timeProvider) : IInboxReplyDraftService
{
    public const string TooLongError = "Koncept odpovědi smí mít nejvýše 10000 znaků.";
    public const string DraftNotFound = "Koncept odpovědi nenalezen.";

    public async Task<(InboxReplyDraftResponse? Response, string? Error, int StatusCode)> SaveAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid emailId, string body, string clientName, CancellationToken cancellationToken = default)
    {
        var (error, statusCode) = await InboxAccess.AuthorizeAsync(organizers, organizerId, userId, isAdmin, cancellationToken);
        if (error is not null)
        {
            return (null, error, statusCode);
        }

        var text = (body ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return (null, InboxReplyService.EmptyTextError, 400);
        }

        if (text.Length > InboxReplyDraft.BodyMaxLength)
        {
            return (null, TooLongError, 400);
        }

        var email = await inbox.GetAsync(organizerId, emailId, cancellationToken);
        if (email is null)
        {
            return (null, InboxService.MessageNotFound, 404);
        }

        // The same two messages the reply refuses: an automatic one is never answered, and one without an address has nobody to answer.
        if (email.IsAutomatic)
        {
            return (null, InboxReplyService.AutomaticMessageError, 400);
        }

        if (InboxReplyAddress.Resolve(email.ReplyTo, email.FromAddress) is null)
        {
            return (null, InboxReplyService.NoReplyAddressError, 400);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        void Fill(InboxReplyDraft target)
        {
            target.CreatedByUserId = userId;
            target.ClientName = clientName;
            target.Body = text.Replace("\r\n", "\n");
            target.UpdatedAt = now;
        }

        var draft = await inbox.GetDraftAsync(emailId, cancellationToken);
        if (draft is not null)
        {
            Fill(draft);
            await inbox.SaveChangesAsync(cancellationToken);
            return (ToResponse(draft), null, 200);
        }

        draft = new InboxReplyDraft { Id = Guid.NewGuid(), InboundEmailId = emailId, CreatedAt = now };
        Fill(draft);
        if (await inbox.TryAddDraftAsync(draft, cancellationToken))
        {
            return (ToResponse(draft), null, 200);
        }

        // Another call stored a draft for the message between the read and the insert (A4): the later call overwrites it, as it would have if it had come a moment later.
        var stored = await inbox.GetDraftAsync(emailId, cancellationToken);
        if (stored is null)
        {
            return (null, InboxService.MessageNotFound, 404);
        }

        Fill(stored);
        await inbox.SaveChangesAsync(cancellationToken);
        return (ToResponse(stored), null, 200);
    }

    public async Task<(string? Error, int StatusCode)> DiscardAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid emailId, CancellationToken cancellationToken = default)
    {
        var (error, statusCode) = await InboxAccess.AuthorizeAsync(organizers, organizerId, userId, isAdmin, cancellationToken);
        if (error is not null)
        {
            return (error, statusCode);
        }

        if (await inbox.GetAsync(organizerId, emailId, cancellationToken) is null)
        {
            return (InboxService.MessageNotFound, 404);
        }

        var draft = await inbox.GetDraftAsync(emailId, cancellationToken);
        if (draft is null)
        {
            return (DraftNotFound, 404);
        }

        inbox.RemoveDraft(draft);
        await inbox.SaveChangesAsync(cancellationToken);
        return (null, 204);
    }

    /// <summary>The draft as the mailbox shows it.</summary>
    public static InboxReplyDraftResponse ToResponse(InboxReplyDraft draft) => new()
    {
        Body = draft.Body,
        ClientName = draft.ClientName,
        CreatedAt = draft.CreatedAt,
        UpdatedAt = draft.UpdatedAt,
    };
}
