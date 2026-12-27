using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Infrastructure.Services;

public sealed partial class ApplicationConversationService
{
    private const string ReadOnly = "U této přihlášky lze zprávy už jen číst.";
    private const string Changed = "Konverzace se mezitím změnila. Načtěte nové zprávy a zkuste to znovu.";
    private const string InvalidText = "Text zprávy může mít nejvýše 10 000 znaků a nesmí obsahovat nulový znak.";
    public const string NotificationCode = "application_conversation_message";

    // Unlike the thread, the application already exists for the very first message. Erasure and status changes lock this same row.
    private async Task<(CampApplication? Application, string? Error, int StatusCode)> LockAsync(
        Guid applicationId, Guid userId, bool isAdmin, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM \"Applications\" WHERE \"Id\" = {applicationId} FOR UPDATE", ct);
        return await LoadAsync(applicationId, userId, isAdmin, ct);
    }

    public async Task<(ConversationMessageResponse? Response, string? Error, int StatusCode)> SendAsync(
        Guid applicationId, Guid userId, bool isAdmin, SendConversationMessageRequest request,
        IReadOnlyList<AttachmentUpload>? attachments, CancellationToken cancellationToken = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var (app, error, status) = await LockAsync(applicationId, userId, isAdmin, cancellationToken);
        if (app is null) return (null, error, status);
        if (request.DraftVersion.HasValue && app.Camp.Organizer.UserId != userId) return (null, Forbidden, 403);
        if (request.ClientMessageId == Guid.Empty) return (null, "Chybí identifikátor zprávy.", 400);
        if (request.Body is { } text && (text.Length > ConversationLimits.BodyLength || text.Contains('\0')))
            return (null, InvalidText, 400);
        var body = string.IsNullOrWhiteSpace(request.Body) ? null : request.Body.Trim();
        if (body is null && (attachments is null or { Count: 0 } || request.DraftVersion.HasValue))
            return (null, "Napište zprávu nebo přidejte přílohu.", 400);

        var (uploads, uploadError) = await ConversationUploads.ReadAsync(attachments, cancellationToken);
        if (uploads is null) return (null, uploadError, 400);
        // A retry after a lost response must also work if it was the send that consumed the draft or closed the reply cycle.
        var hash = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            body, request.DraftVersion, attachments = uploads.Select(f => new { f.Name, Hash = SHA256.HashData(f.Content) })
        }));
        var previous = await db.ConversationMessages.AsNoTracking().Include(m => m.Attachments).SingleOrDefaultAsync(m =>
            m.ApplicationId == applicationId && m.AuthorId == userId && m.ClientMessageId == request.ClientMessageId, cancellationToken);
        if (previous is not null)
            return previous.RequestHash.SequenceEqual(hash) ? (ToResponse(previous, userId), null, 200) : (null, "Tento identifikátor už patří jiné zprávě.", 409);
        if (!CanSend(app)) return (null, ReadOnly, 409);

        var thread = await db.ApplicationConversations.Include(t => t.Draft).SingleOrDefaultAsync(t => t.ApplicationId == applicationId, cancellationToken);
        if (request.DraftVersion is { } version && (thread?.Draft is not { } draft || draft.OwnerId != userId ||
            draft.Version != version || draft.LastSequence != thread.LastSequence))
            return (null, Changed, 409);
        if (thread is null)
        {
            thread = new ApplicationConversation { ApplicationId = applicationId };
            db.ApplicationConversations.Add(thread);
        }
        if (thread.Draft is not null) db.ConversationDrafts.Remove(thread.Draft);
        var now = time.GetUtcNow().UtcDateTime;
        var message = new ConversationMessage
        {
            Id = Guid.NewGuid(), ApplicationId = applicationId, AuthorId = userId, FromOrganizer = userId != app.ParentId,
            ClientMessageId = request.ClientMessageId, RequestHash = hash, Sequence = ++thread.LastSequence, CreatedAt = now, Body = body
        };
        thread.Status = message.FromOrganizer ? ConversationStatus.WaitingForParent : ConversationStatus.NeedsReply;
        thread.LastMessageAt = now;
        bool queued;
        try
        {
            foreach (var upload in uploads)
            {
                using var stream = new MemoryStream(upload.Content, writable: false);
                var path = await storage.SaveConversationAttachmentAsync(applicationId, stream, cancellationToken);
                message.Attachments.Add(new ConversationAttachment
                {
                    Id = Guid.NewGuid(), MessageId = message.Id, FileName = upload.Name, ContentType = upload.ContentType,
                    Size = upload.Content.Length, StoragePath = path
                });
            }
            db.ConversationMessages.Add(message);
            queued = await NotifyAsync(app, thread, message.FromOrganizer, now, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(CancellationToken.None);
        }
        catch
        {
            foreach (var file in message.Attachments)
            {
                try { await storage.DeleteFileAsync(file.StoragePath, CancellationToken.None); }
                catch (Exception ex) { logger.LogWarning("Could not remove a conversation attachment after rollback ({ExceptionType})", ex.GetType().Name); }
            }
            throw;
        }
        if (queued) signal.Notify();
        return (ToResponse(message, userId), null, 200);
    }

    private async Task<bool> NotifyAsync(CampApplication app, ApplicationConversation thread, bool toParent, DateTime now, CancellationToken ct)
    {
        var last = toParent ? thread.ParentNotifiedAt : thread.OrganizerNotifiedAt;
        if (last > now.AddMinutes(-30)) return false;
        var recipient = (toParent ? app.Parent.Email : app.Camp.Organizer.ContactEmail).Trim();
        if (recipient.Length == 0 || recipient.Any(char.IsControl) || AnonymizedAccount.IsUndeliverable(recipient)) return false;
        var link = (toParent ? urls.BuildParentApplicationUrl(app.Id) : urls.BuildOrganizerApplicationUrl(app.CampId, app.Id)) + "?tab=messages";
        // An account notice, not an e-mail in either mailbox. No application log, reply threading, copy of the message or names.
        var queued = await queue.PublishEmailAsync(new EmailMessage
        {
            TemplateCode = NotificationCode,
            NoticeToOrganizerId = toParent ? null : app.Camp.OrganizerId,
            To = recipient, ToName = recipient,
            Subject = "Nová zpráva u přihlášky",
            Body = $"<p>U přihlášky máte novou zprávu.</p><p><a href=\"{EmailHtml.Encode(link)}\">Přihlásit se a zobrazit zprávy</a></p>",
            Headers = new Dictionary<string, string>
            {
                ["Auto-Submitted"] = "auto-generated",
                [InboundMailRules.NotificationHeader] = "application-conversation"
            }
        }, ct);
        if (queued)
        {
            if (toParent) thread.ParentNotifiedAt = now;
            else thread.OrganizerNotifiedAt = now;
        }
        return queued;
    }

    public async Task<(string? Error, int StatusCode)> MarkReadAsync(
        Guid applicationId, Guid userId, bool isAdmin, int sequence, CancellationToken cancellationToken = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var (app, error, status) = await LockAsync(applicationId, userId, isAdmin, cancellationToken);
        if (app is null) return (error, status);
        var last = await db.ApplicationConversations.Where(t => t.ApplicationId == applicationId).Select(t => (int?)t.LastSequence).SingleOrDefaultAsync(cancellationToken);
        if (last is null) return (Missing, 404);
        if (sequence < 1 || sequence > last) return ("Neplatné číslo zprávy.", 400);
        var reader = await db.ConversationReaders.SingleOrDefaultAsync(r => r.ApplicationId == applicationId && r.UserId == userId, cancellationToken);
        if (reader is null)
            db.ConversationReaders.Add(new ConversationReader { ApplicationId = applicationId, UserId = userId, LastReadSequence = sequence });
        else if (reader.LastReadSequence < sequence)
            reader.LastReadSequence = sequence;
        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return (null, 204);
    }

    public async Task<(string? Error, int StatusCode)> ResolveAsync(
        Guid applicationId, Guid userId, bool isAdmin, int sequence, CancellationToken cancellationToken = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var (app, error, status) = await LockAsync(applicationId, userId, isAdmin, cancellationToken);
        if (app is null) return (error, status);
        if (app.ParentId == userId) return (Forbidden, 403);
        if (!CanSend(app)) return (ReadOnly, 409);
        var thread = await db.ApplicationConversations.Include(t => t.Draft).SingleOrDefaultAsync(t => t.ApplicationId == applicationId, cancellationToken);
        if (thread is null) return (Missing, 404);
        if (thread.LastSequence != sequence) return (Changed, 409);
        thread.Status = ConversationStatus.Resolved;
        if (thread.Draft is not null) db.ConversationDrafts.Remove(thread.Draft);
        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return (null, 204);
    }

    public async Task<(ConversationDraftResponse? Response, string? Error, int StatusCode)> SaveDraftAsync(
        Guid applicationId, Guid userId, bool isAdmin, int lastSequence, string body, CancellationToken cancellationToken = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var (app, error, status) = await LockAsync(applicationId, userId, isAdmin, cancellationToken);
        if (app is null) return (null, error, status);
        if (app.Camp.Organizer.UserId != userId) return (null, Forbidden, 403);
        if (!CanSend(app)) return (null, ReadOnly, 409);
        if (string.IsNullOrWhiteSpace(body)) return (null, "Návrh nesmí být prázdný.", 400);
        if (body.Length > ConversationLimits.BodyLength || body.Contains('\0')) return (null, InvalidText, 400);
        var thread = await db.ApplicationConversations.Include(t => t.Draft).SingleOrDefaultAsync(t => t.ApplicationId == applicationId, cancellationToken);
        if (thread is null) return (null, Missing, 404);
        if (thread.LastSequence != lastSequence || thread.Status == ConversationStatus.Resolved) return (null, Changed, 409);
        var draft = thread.Draft ??= new ConversationDraft { ApplicationId = applicationId };
        draft.OwnerId = userId;
        draft.LastSequence = lastSequence;
        draft.Version = Guid.NewGuid();
        draft.Body = body.Trim();
        draft.CreatedAt = time.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return (new(draft.Version, draft.LastSequence, draft.CreatedAt, draft.Body), null, 200);
    }
}
