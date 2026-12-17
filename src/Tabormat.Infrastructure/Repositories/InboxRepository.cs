using Microsoft.EntityFrameworkCore;
using Npgsql;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Infrastructure.Repositories;

public class InboxRepository : IInboxRepository
{
    private readonly TabormatDbContext _context;

    public InboxRepository(TabormatDbContext context)
    {
        _context = context;
    }

    // The e-mails a list shows with these filters: the list, and "mark all as read" that must touch exactly what the list would show.
    private IQueryable<InboundEmail> Selected(Guid organizerId, InboxFilter filter) => Selected(_context, organizerId, filter);

    /// <summary>The same selection for the list of the threads (<see cref="MailThreadRepository"/>).</summary>
    internal static IQueryable<InboundEmail> Selected(TabormatDbContext context, Guid organizerId, InboxFilter filter)
    {
        var query = context.InboundEmails.Where(e => e.OrganizerId == organizerId);

        query = filter.Archived ? query.Where(e => e.ArchivedAt != null) : query.Where(e => e.ArchivedAt == null);

        if (filter.UnreadOnly)
        {
            query = query.Where(e => e.ReadAt == null);
        }

        if (filter.CampId is { } campId)
        {
            query = query.Where(e => e.CampId == campId);
        }

        if (filter.ApplicationId is { } applicationId)
        {
            query = query.Where(e => e.ApplicationId == applicationId);
        }

        if (filter.Unassigned)
        {
            query = query.Where(e => e.ApplicationId == null && e.CampId == null);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            query = query.Where(e =>
                SearchDbFunctions.Unaccent(e.Subject).ToLower().Contains(SearchDbFunctions.Unaccent(term).ToLower())
                || SearchDbFunctions.Unaccent(e.FromAddress).ToLower().Contains(SearchDbFunctions.Unaccent(term).ToLower())
                || SearchDbFunctions.Unaccent(e.FromName).ToLower().Contains(SearchDbFunctions.Unaccent(term).ToLower()));
        }

        return query;
    }

    public async Task<(IReadOnlyList<InboxListRow> Items, int TotalCount)> ListAsync(
        Guid organizerId, InboxFilter filter, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var query = Selected(organizerId, filter).AsNoTracking();

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(e => e.ReceivedAt)
            .ThenByDescending(e => e.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(e => new InboxListRow(
                e.Id,
                e.FromAddress,
                e.FromName,
                e.Subject,
                e.Preview,
                e.ReceivedAt,
                e.ReadAt,
                e.ArchivedAt,
                // An answer that is known to have failed is no answer: the flag says "Odpovězeno" only when something went out (or is on its way).
                e.Replies.Any(r => r.DeliveryStatus != EmailDeliveryStatus.Failed),
                e.IsAutomatic,
                e.Attachments.Count(a => !a.IsInline),
                e.CampId,
                e.Camp != null ? e.Camp.Name : null,
                e.ApplicationId,
                _context.ChildInfos.Where(c => c.ApplicationId == e.ApplicationId).Select(c => c.FirstName + " " + c.LastName).FirstOrDefault(),
                e.AssignmentSource,
                e.SenderVerification,
                e.ThreadKey))
            .ToListAsync(cancellationToken);

        return (items, total);
    }

    public Task<int> CountUnreadAsync(Guid organizerId, Guid? campId = null, CancellationToken cancellationToken = default) =>
        _context.InboundEmails.CountAsync(
            e => e.OrganizerId == organizerId && e.ReadAt == null && e.ArchivedAt == null && (campId == null || e.CampId == campId),
            cancellationToken);

    public async Task<IReadOnlyList<InboundEmail>> GetManyAsync(
        Guid organizerId, IReadOnlyCollection<Guid> emailIds, CancellationToken cancellationToken = default) =>
        await _context.InboundEmails
            .Include(e => e.InboundMessage)
            .Where(e => e.OrganizerId == organizerId && emailIds.Contains(e.Id))
            .ToListAsync(cancellationToken);

    public Task<int> MarkAllReadAsync(Guid organizerId, InboxFilter filter, DateTime readAt, CancellationToken cancellationToken = default) =>
        Selected(organizerId, filter with { UnreadOnly = true })
            .ExecuteUpdateAsync(set => set.SetProperty(e => e.ReadAt, readAt), cancellationToken);

    public async Task<IReadOnlyList<InboundEmailReply>> GetRepliesAsync(Guid emailId, CancellationToken cancellationToken = default) =>
        await _context.InboundEmailReplies
            .AsNoTracking()
            .Include(r => r.Attachments)
            .Where(r => r.InboundEmailId == emailId)
            .OrderBy(r => r.SentAt)
            .ThenBy(r => r.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ApplicationEmailLog>> GetHistoryOfRepliesAsync(
        IReadOnlyCollection<Guid> emailIds, CancellationToken cancellationToken = default) =>
        await _context.ApplicationEmailLogs
            .Where(l => _context.InboundEmailReplies.Any(r => emailIds.Contains(r.InboundEmailId) && r.EmailMessageId == l.EmailMessageId))
            .ToListAsync(cancellationToken);

    public void AddReply(InboundEmailReply reply) => _context.InboundEmailReplies.Add(reply);

    public Task<InboxReplyDraft?> GetDraftAsync(Guid emailId, CancellationToken cancellationToken = default) =>
        _context.InboxReplyDrafts.FirstOrDefaultAsync(d => d.InboundEmailId == emailId, cancellationToken);

    public void AddDraft(InboxReplyDraft draft) => _context.InboxReplyDrafts.Add(draft);

    public async Task<bool> TryAddDraftAsync(InboxReplyDraft draft, CancellationToken cancellationToken = default)
    {
        _context.InboxReplyDrafts.Add(draft);
        try
        {
            await _context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // The draft of the message is there already. The new one did not get in, so it is forgotten: the next save of this context must not insert it again.
            _context.Entry(draft).State = EntityState.Detached;
            return false;
        }
    }

    public void RemoveDraft(InboxReplyDraft draft) => _context.InboxReplyDrafts.Remove(draft);

    public Task<InboundEmail?> GetAsync(Guid organizerId, Guid emailId, CancellationToken cancellationToken = default) =>
        _context.InboundEmails
            .Include(e => e.Attachments)
            .Include(e => e.Camp)
            .Include(e => e.InboundMessage)
            .FirstOrDefaultAsync(e => e.Id == emailId && e.OrganizerId == organizerId, cancellationToken);

    public async Task<IReadOnlyList<InboxApplicationRow>> FindApplicationsAsync(
        Guid organizerId,
        string? senderAddress,
        string? search,
        Guid? includeApplicationId,
        Guid? campId,
        int limit,
        CancellationToken cancellationToken = default)
    {
        var applications = SubmittedApplicationsOf(organizerId);
        if (campId is { } onlyCamp)
        {
            applications = applications.Where(a => a.CampId == onlyCamp);
        }

        var sender = string.IsNullOrWhiteSpace(senderAddress) ? null : senderAddress.Trim().ToLowerInvariant();
        var term = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        var included = includeApplicationId;

        // The suggestion by the sender puts the applications of his account before the ones that only name his address as a guardian (D-121): the guardian's address is a text a parent wrote,
        // and a parent who names an address as his own guardian must not take the first place of that address' family, the newer the application is.
        var accountOf = term is null ? sender : null;

        if (term is not null)
        {
            // The search replaces the suggestion by the sender: the organizer looks for another application than the one the sender has.
            applications = applications.Where(a =>
                a.Id == included
                || _context.ChildInfos.Any(c => c.ApplicationId == a.Id
                    && SearchDbFunctions.Unaccent(c.FirstName + " " + c.LastName).ToLower().Contains(SearchDbFunctions.Unaccent(term).ToLower()))
                || _context.PrimaryGuardians.Any(g => g.ApplicationId == a.Id
                    && (SearchDbFunctions.Unaccent(g.FirstName + " " + g.LastName).ToLower().Contains(SearchDbFunctions.Unaccent(term).ToLower())
                        || g.Email.ToLower().Contains(term.ToLower())))
                || _context.SecondaryGuardians.Any(g => g.ApplicationId == a.Id
                    && (SearchDbFunctions.Unaccent(g.FirstName + " " + g.LastName).ToLower().Contains(SearchDbFunctions.Unaccent(term).ToLower())
                        || (g.Email != null && g.Email.ToLower().Contains(term.ToLower()))))
                || a.Parent.Email.ToLower().Contains(term.ToLower()));
        }
        else if (sender is not null)
        {
            applications = applications.Where(a =>
                a.Id == included
                || a.Parent.Email.ToLower() == sender
                || _context.PrimaryGuardians.Any(g => g.ApplicationId == a.Id && g.Email.ToLower() == sender)
                || _context.SecondaryGuardians.Any(g => g.ApplicationId == a.Id && g.Email != null && g.Email.ToLower() == sender));
        }
        else if (included is not null)
        {
            applications = applications.Where(a => a.Id == included);
        }
        else
        {
            return [];
        }

        return await ToRows(applications
                .OrderBy(a => a.Id == included ? 0 : 1)
                .ThenBy(a => accountOf != null && a.Parent.Email.ToLower() == accountOf ? 0 : 1)
                .ThenByDescending(a => a.SubmittedAt)
                .ThenBy(a => a.Id)
                .Take(limit))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, string>> GetTextHeadsAsync(
        Guid organizerId, IReadOnlyCollection<Guid> emailIds, int length, CancellationToken cancellationToken = default) =>
        (await _context.InboundEmails.AsNoTracking()
            .Where(e => e.OrganizerId == organizerId && emailIds.Contains(e.Id))
            .Select(e => new { e.Id, Head = e.TextBody.Substring(0, Math.Min(length, e.TextBody.Length)) })
            .ToListAsync(cancellationToken))
        .ToDictionary(row => row.Id, row => row.Head);

    public async Task<IReadOnlyList<InboxApplicationRow>> FindApplicationsBySendersAsync(
        Guid organizerId, IReadOnlyCollection<string> senderAddresses, int limit, CancellationToken cancellationToken = default)
    {
        var senders = senderAddresses.Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim().ToLowerInvariant()).Distinct().ToList();
        if (senders.Count == 0)
        {
            return [];
        }

        var applications = SubmittedApplicationsOf(organizerId).Where(a =>
            senders.Contains(a.Parent.Email.ToLower())
            || _context.PrimaryGuardians.Any(g => g.ApplicationId == a.Id && senders.Contains(g.Email.ToLower()))
            || _context.SecondaryGuardians.Any(g => g.ApplicationId == a.Id && g.Email != null && senders.Contains(g.Email.ToLower())));

        // The applications of the accounts of the senders first, so that the limit never cuts a family's own application for the ones that only name its address as a guardian (D-121).
        return await ToRows(applications
                .OrderBy(a => senders.Contains(a.Parent.Email.ToLower()) ? 0 : 1)
                .ThenByDescending(a => a.SubmittedAt)
                .ThenBy(a => a.Id)
                .Take(limit))
            .ToListAsync(cancellationToken);
    }

    public Task<InboxApplicationRow?> GetApplicationAsync(Guid organizerId, Guid applicationId, CancellationToken cancellationToken = default) =>
        ToRows(SubmittedApplicationsOf(organizerId).Where(a => a.Id == applicationId)).FirstOrDefaultAsync(cancellationToken);

    public void Remove(InboundEmail email)
    {
        // Deleting the queue row takes its e-mail and the attachments with it (cascade): a processed message is no use without its e-mail.
        _context.InboundMessages.Remove(email.InboundMessage);
    }

    public async Task<bool> RawPathInUseAsync(string rawPath, Guid exceptMessageId, CancellationToken cancellationToken = default) =>
        await _context.InboundMessages.AnyAsync(m => m.RawPath == rawPath && m.Id != exceptMessageId, cancellationToken)
        || await _context.InboundEmails.AnyAsync(e => e.RawPath == rawPath && e.InboundMessageId != exceptMessageId, cancellationToken);

    public async Task<InboxStatusCounts> GetStatusCountsAsync(Guid organizerId, CancellationToken cancellationToken = default)
    {
        var emails = _context.InboundEmails.AsNoTracking().Where(e => e.OrganizerId == organizerId);
        var messages = _context.InboundMessages.AsNoTracking().Where(m => m.OrganizerId == organizerId);

        // One after another: a DbContext does not run two queries at once.
        var total = await emails.CountAsync(cancellationToken);
        var unassigned = await emails.CountAsync(e => e.ApplicationId == null && e.CampId == null, cancellationToken);
        var unread = await emails.CountAsync(e => e.ReadAt == null && e.ArchivedAt == null, cancellationToken);
        var archived = await emails.CountAsync(e => e.ArchivedAt != null, cancellationToken);
        var lastReceived = await messages.MaxAsync(m => (DateTime?)m.ReceivedAt, cancellationToken);
        var pending = await messages.CountAsync(
            m => m.Status == InboundMessageStatus.Received || m.Status == InboundMessageStatus.Processing, cancellationToken);
        var failed = await messages.CountAsync(m => m.Status == InboundMessageStatus.Failed, cancellationToken);

        return new InboxStatusCounts(total, unassigned, unread, archived, lastReceived, pending, failed);
    }

    public Task<int> CountFailedDeliveriesAsync(Guid organizerId, DateTime since, CancellationToken cancellationToken = default) =>
        _context.ApplicationEmailLogs.CountAsync(
            l => l.DeliveryStatus == EmailDeliveryStatus.Failed && l.SentAt >= since && l.Application.Camp.OrganizerId == organizerId,
            cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) => _context.SaveChangesAsync(cancellationToken);

    // A draft does not exist for the organizer (D-019, D-031), and a deleted camp is no place to assign anything to.
    private IQueryable<CampApplication> SubmittedApplicationsOf(Guid organizerId) =>
        _context.Applications.AsNoTracking()
            .Where(a => a.SubmittedAt != null && a.Camp.OrganizerId == organizerId && a.Camp.DeletedAt == null);

    private IQueryable<InboxApplicationRow> ToRows(IQueryable<CampApplication> applications) =>
        applications.Select(a => new InboxApplicationRow(
            a.Id,
            a.CampId,
            a.Camp.Name,
            _context.ChildInfos.Where(c => c.ApplicationId == a.Id).Select(c => c.FirstName + " " + c.LastName).FirstOrDefault() ?? string.Empty,
            a.Status,
            a.ParentId,
            a.Parent.Email,
            _context.PrimaryGuardians.Where(g => g.ApplicationId == a.Id).Select(g => g.Email).FirstOrDefault(),
            _context.SecondaryGuardians.Where(g => g.ApplicationId == a.Id).Select(g => g.Email).FirstOrDefault(),
            _context.PrimaryGuardians.Where(g => g.ApplicationId == a.Id).Select(g => (g.FirstName + " " + g.LastName).Trim()).FirstOrDefault()));
}
