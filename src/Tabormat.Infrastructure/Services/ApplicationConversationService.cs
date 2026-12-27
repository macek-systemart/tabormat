using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Infrastructure.Services;

public sealed partial class ApplicationConversationService(
    TabormatDbContext db, TeamAccess team, IFileStorageService storage, TimeProvider time,
    IEmailTemplateRenderer urls, IEmailQueueService queue, IEmailOutboxSignal signal,
    ILogger<ApplicationConversationService> logger) : IApplicationConversationService
{
    private const string InvalidPage = "Neplatné stránkování zpráv.";
    private const string Missing = "Konverzace nenalezena.";
    private const string Forbidden = ResourceAccess.AccessDenied;

    private async Task<bool> IsLeaderAsync(Guid organizerId, Guid userId, CancellationToken ct) =>
        new Caller(userId, false, team).IsLeaderOf(organizerId) &&
        await db.OrganizerMembers.AnyAsync(m => m.UserId == userId && m.OrganizerId == organizerId && m.IsActive && m.Role == TeamRole.Leader, ct);

    private async Task<(CampApplication? Application, string? Error, int StatusCode)> LoadAsync(
        Guid applicationId, Guid userId, bool isAdmin, CancellationToken ct)
    {
        if (isAdmin || team.Role == TeamRole.Viewer) return (null, Forbidden, 403);
        var app = await db.Applications.AsNoTracking().Where(a => a.Id == applicationId)
            .Select(a => new CampApplication
            {
                Id = a.Id, SubmittedAt = a.SubmittedAt, Status = a.Status, ParentId = a.ParentId, CampId = a.CampId,
                Parent = new User { Email = a.Parent.Email, DeletedAt = a.Parent.DeletedAt },
                Camp = new Camp
                {
                    OrganizerId = a.Camp.OrganizerId,
                    Organizer = new Organizer
                    {
                        Id = a.Camp.OrganizerId, UserId = a.Camp.Organizer.UserId, ContactEmail = a.Camp.Organizer.ContactEmail
                    }
                }
            }).SingleOrDefaultAsync(ct);
        if (app is null) return (null, ResourceAccess.ApplicationNotFound, 404);
        var access = ResourceAccess.ForApplicationConversation(app, new Caller(userId, isAdmin, team));
        if (access.IsDenied) return (null, access.Error, access.StatusCode);
        if (team.Role is not null && !await IsLeaderAsync(app.Camp.OrganizerId, userId, ct) ||
            app.ParentId == userId && app.Parent.DeletedAt is not null)
            return (null, Forbidden, 403);
        return (app, null, 200);
    }

    private static bool CanSend(CampApplication app) => app.Parent.DeletedAt is null &&
        app.Status is not (ApplicationStatus.Cancelled or ApplicationStatus.Rejected);

    private sealed class ReadState
    {
        public required ApplicationConversation Thread { get; init; }
        public int LastRead { get; init; }
        public int Unread { get; init; }
    }

    private IQueryable<ReadState> WithReadState(Guid userId) =>
        from thread in db.ApplicationConversations.AsNoTracking()
        where thread.Application.SubmittedAt != null
        let lastRead = thread.Readers.Where(r => r.UserId == userId).Select(r => (int?)r.LastReadSequence).FirstOrDefault() ?? 0
        select new ReadState
        {
            Thread = thread,
            LastRead = lastRead,
            Unread = thread.Messages.Count(m => m.Sequence > lastRead && m.AuthorId != userId)
        };

    public async Task<(ApplicationConversationResponse? Response, string? Error, int StatusCode)> GetAsync(
        Guid applicationId, Guid userId, bool isAdmin, int? beforeSequence = null, int? afterSequence = null,
        int pageSize = 30, CancellationToken cancellationToken = default)
    {
        var (app, error, status) = await LoadAsync(applicationId, userId, isAdmin, cancellationToken);
        if (app is null) return (null, error, status);
        if (beforeSequence is <= 0 || afterSequence is < 0 || beforeSequence.HasValue && afterSequence.HasValue || pageSize is < 1 or > ConversationLimits.MaxPageSize)
            return (null, InvalidPage, 400);

        var state = await WithReadState(userId).SingleOrDefaultAsync(s => s.Thread.ApplicationId == applicationId, cancellationToken);
        if (state is null) return (new(null, CanSend(app), 0, 0, 0, false, false, [], null), null, 200);
        var last = state.Thread.LastSequence;
        // Bound both queries by the same head: a concurrent append will be picked up by the next poll, not skipped by this one.
        List<ConversationMessage> messages = [];
        if (afterSequence is null || afterSequence < last)
        {
            var query = db.ConversationMessages.AsNoTracking().Include(m => m.Attachments)
                .Where(m => m.ApplicationId == applicationId && m.Sequence <= last);
            if (beforeSequence is { } before) query = query.Where(m => m.Sequence < before);
            messages = afterSequence is { } after
                ? await query.Where(m => m.Sequence > after).OrderBy(m => m.Sequence).Take(pageSize).ToListAsync(cancellationToken)
                : await query.OrderByDescending(m => m.Sequence).Take(pageSize).ToListAsync(cancellationToken);
            if (afterSequence is null) messages.Reverse();
        }

        ConversationDraftResponse? draft = null;
        if (app.Camp.Organizer.UserId == userId && CanSend(app))
            draft = await db.ConversationDrafts.AsNoTracking().Where(d => d.ApplicationId == applicationId && d.OwnerId == userId && d.LastSequence == last)
                .Select(d => new ConversationDraftResponse(d.Version, d.LastSequence, d.CreatedAt, d.Body)).SingleOrDefaultAsync(cancellationToken);

        return (new(state.Thread.Status, CanSend(app), last, state.LastRead, state.Unread,
            messages.Count > 0 && messages[0].Sequence > 1, messages.Count > 0 && messages[^1].Sequence < last,
            messages.Select(m => ToResponse(m, userId)).ToList(), draft), null, 200);
    }

    public async Task<(ConversationQueueResponse? Response, string? Error, int StatusCode)> ListAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid? campId = null, ConversationStatus? status = null,
        bool unreadOnly = false, int page = 1, int pageSize = 20, CancellationToken cancellationToken = default)
    {
        if (isAdmin || team.Role == TeamRole.Viewer) return (null, Forbidden, 403);
        var owner = await db.Organizers.Where(o => o.Id == organizerId).Select(o => (Guid?)o.UserId).SingleOrDefaultAsync(cancellationToken);
        if (owner is null) return (null, "Pořadatel nenalezen.", 404);
        if (owner != userId && !await IsLeaderAsync(organizerId, userId, cancellationToken)) return (null, Forbidden, 403);
        if (campId is { } camp && !await db.Camps.AnyAsync(c => c.Id == camp && c.OrganizerId == organizerId, cancellationToken))
            return (null, "Akce nenalezena.", 404);
        if (page < 1 || pageSize is < 1 or > ConversationLimits.MaxPageSize || (long)(page - 1) * pageSize > int.MaxValue)
            return (null, InvalidPage, 400);
        if (status.HasValue && !Enum.IsDefined(status.Value)) return (null, "Neplatný stav konverzace.", 400);

        var query = WithReadState(userId).Where(s => s.Thread.Application.Camp.OrganizerId == organizerId);
        if (campId.HasValue) query = query.Where(s => s.Thread.Application.CampId == campId);
        var unread = await query.CountAsync(s => s.Unread > 0, cancellationToken);
        var active = query.Where(s => s.Thread.Application.Status != ApplicationStatus.Rejected &&
            s.Thread.Application.Status != ApplicationStatus.Cancelled && s.Thread.Application.Parent.DeletedAt == null);
        var needsReply = await active.CountAsync(s => s.Thread.Status == ConversationStatus.NeedsReply, cancellationToken);
        if (status is ConversationStatus.NeedsReply or ConversationStatus.WaitingForParent) query = active;
        if (status.HasValue) query = query.Where(s => s.Thread.Status == status);
        if (unreadOnly) query = query.Where(s => s.Unread > 0);
        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderByDescending(s => s.Thread.LastMessageAt).ThenByDescending(s => s.Thread.ApplicationId)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(s => new ConversationQueueItemResponse(
                s.Thread.ApplicationId, s.Thread.Application.CampId, s.Thread.Application.Camp.Name,
                db.ChildInfos.Where(c => c.ApplicationId == s.Thread.ApplicationId).Select(c => (c.FirstName + " " + c.LastName).Trim()).FirstOrDefault(),
                s.Thread.LastMessageAt, s.Thread.Status, s.Thread.LastSequence, s.Unread,
                s.Thread.Application.Status != ApplicationStatus.Rejected && s.Thread.Application.Status != ApplicationStatus.Cancelled &&
                s.Thread.Application.Parent.DeletedAt == null))
            .ToListAsync(cancellationToken);
        return (new(items, total, page, pageSize, unread, needsReply), null, 200);
    }

    public async Task<(List<ParentConversationUnreadResponse>? Response, string? Error, int StatusCode)> ParentUnreadAsync(
        Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        if (isAdmin || team.Role is not null || !await db.Users.AnyAsync(u => u.Id == userId && u.Role == UserRole.Parent && u.DeletedAt == null, cancellationToken))
            return (null, Forbidden, 403);
        var items = await WithReadState(userId).Where(s => s.Thread.Application.ParentId == userId && s.Unread > 0)
            .Select(s => new ParentConversationUnreadResponse(s.Thread.ApplicationId, s.Unread)).ToListAsync(cancellationToken);
        return (items, null, 200);
    }

    public async Task<(byte[]? FileBytes, string? FileName, string? ContentType, string? Error, int StatusCode)> GetAttachmentAsync(
        Guid applicationId, Guid messageId, Guid attachmentId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var (app, error, status) = await LoadAsync(applicationId, userId, isAdmin, cancellationToken);
        if (app is null) return (null, null, null, error, status);
        var file = await db.ConversationAttachments.AsNoTracking().SingleOrDefaultAsync(f =>
            f.Id == attachmentId && f.MessageId == messageId && f.Message.ApplicationId == applicationId, cancellationToken);
        if (file is null) return (null, null, null, "Příloha nenalezena.", 404);
        var (bytes, readError, code) = await storage.GetFileAsync(file.StoragePath, cancellationToken);
        return (bytes, file.FileName, file.ContentType, readError, code);
    }

    private static ConversationMessageResponse ToResponse(ConversationMessage message, Guid userId) =>
        new(message.Id, message.Sequence, message.CreatedAt, message.FromOrganizer, message.AuthorId == userId, message.Body,
            message.Attachments.Select(f => new ConversationAttachmentResponse(f.Id, f.FileName, f.ContentType, f.Size)).ToList());
}
