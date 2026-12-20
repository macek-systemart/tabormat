using Microsoft.EntityFrameworkCore;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.Repositories;

public class MailThreadRepository : IMailThreadRepository
{
    // Enough of the text of a sent message for a preview of about 140 characters. A text cut here ends with the ellipsis, so that the preview made of it never looks whole.
    private const int TextHeadLength = 300;

    private readonly TabormatDbContext _context;

    public MailThreadRepository(TabormatDbContext context)
    {
        _context = context;
    }

    private IQueryable<InboundEmail> Received(MailThreadScope scope) =>
        _context.InboundEmails.AsNoTracking()
            .Where(e => e.OrganizerId == scope.OrganizerId && (scope.ApplicationId == null || e.ApplicationId == scope.ApplicationId));

    private IQueryable<InboundEmailReply> Answers(MailThreadScope scope) =>
        _context.InboundEmailReplies.AsNoTracking()
            .Where(r => r.InboundEmail.OrganizerId == scope.OrganizerId && (scope.ApplicationId == null || r.InboundEmail.ApplicationId == scope.ApplicationId));

    private IQueryable<ApplicationEmailLog> History(MailThreadScope scope) =>
        _context.ApplicationEmailLogs.AsNoTracking()
            .Where(l => l.Application.Camp.OrganizerId == scope.OrganizerId && (scope.ApplicationId == null || l.ApplicationId == scope.ApplicationId));

    public async Task<(IReadOnlyList<Guid> ThreadIds, int TotalCount)> ListAsync(
        MailThreadScope scope, InboxFilter? filter, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var moments = Received(scope).Select(e => new { e.ThreadKey, At = e.ReceivedAt })
            .Concat(Answers(scope).Select(r => new { r.InboundEmail.ThreadKey, At = r.SentAt }))
            .Concat(History(scope).Select(l => new { l.ThreadKey, At = l.SentAt }));
        if (filter is not null)
        {
            var selected = InboxRepository.Selected(_context, scope.OrganizerId, filter).Select(e => e.ThreadKey);
            moments = moments.Where(moment => selected.Contains(moment.ThreadKey));
        }

        var threads = moments.GroupBy(moment => moment.ThreadKey).Select(thread => new { Id = thread.Key, LastAt = thread.Max(moment => moment.At) });
        var total = await threads.CountAsync(cancellationToken);
        var ids = await threads
            .OrderByDescending(thread => thread.LastAt)
            .ThenByDescending(thread => thread.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(thread => thread.Id)
            .ToListAsync(cancellationToken);

        return (ids, total);
    }

    public async Task<IReadOnlyList<MailThreadRow>> GetRowsAsync(
        MailThreadScope scope, IReadOnlyCollection<Guid> threadIds, CancellationToken cancellationToken = default)
    {
        if (threadIds.Count == 0)
        {
            return [];
        }

        var received = await Received(scope)
            .Where(e => threadIds.Contains(e.ThreadKey))
            .Select(e => new MailThreadRow
            {
                Id = e.Id,
                Source = MailThreadMessageSource.Received,
                ThreadId = e.ThreadKey,
                At = e.ReceivedAt,
                Address = e.FromAddress,
                ReplyTo = e.ReplyTo,
                Name = e.FromName,
                Subject = e.Subject,
                Text = e.Preview,
                IsRead = e.ReadAt != null,
                IsArchived = e.ArchivedAt != null,
                IsAutomatic = e.IsAutomatic,
                HasAttachments = e.Attachments.Any(a => !a.IsInline),
                SenderVerification = e.SenderVerification,
                CampId = e.CampId,
                CampName = e.Camp != null ? e.Camp.Name : null,
                ApplicationId = e.ApplicationId,
                ApplicationChildName = _context.ChildInfos.Where(c => c.ApplicationId == e.ApplicationId).Select(c => c.FirstName + " " + c.LastName).FirstOrDefault()
            })
            .ToListAsync(cancellationToken);

        // An answer belongs where the message it answers does: its camp and its application are those of the message.
        var answers = await Answers(scope)
            .Where(r => threadIds.Contains(r.InboundEmail.ThreadKey))
            .Select(r => new MailThreadRow
            {
                Id = r.Id,
                Source = MailThreadMessageSource.Answer,
                ThreadId = r.InboundEmail.ThreadKey,
                At = r.SentAt,
                Address = r.Recipient,
                Subject = r.Subject,
                Text = r.Body.Length > TextHeadLength ? r.Body.Substring(0, TextHeadLength) + InboundPreview.Ellipsis : r.Body,
                HasAttachments = r.Attachments.Any(),
                EmailMessageId = r.EmailMessageId,
                DeliveryStatus = r.DeliveryStatus
            })
            .ToListAsync(cancellationToken);

        var history = await History(scope)
            .Where(l => threadIds.Contains(l.ThreadKey))
            .Select(l => new MailThreadRow
            {
                Id = l.Id,
                Source = MailThreadMessageSource.History,
                ThreadId = l.ThreadKey,
                At = l.SentAt,
                Address = l.MailTarget == ParentMailTarget.Contact ? "Kontaktní e-mail rodiče" : l.Application.Parent.Email,
                ContactFingerprint = l.ContactFingerprint,
                Subject = l.Subject,
                Text = l.BodyText == null ? string.Empty : l.BodyText.Length > TextHeadLength ? l.BodyText.Substring(0, TextHeadLength) + InboundPreview.Ellipsis : l.BodyText,
                HasAttachments = l.AttachmentNames != null && l.AttachmentNames != string.Empty,
                CampId = l.Application.CampId,
                CampName = l.Application.Camp.Name,
                ApplicationId = l.ApplicationId,
                ApplicationChildName = _context.ChildInfos.Where(c => c.ApplicationId == l.ApplicationId).Select(c => c.FirstName + " " + c.LastName).FirstOrDefault(),
                EmailMessageId = l.EmailMessageId,
                DeliveryStatus = l.DeliveryStatus
            })
            .ToListAsync(cancellationToken);

        // One e-mail is one message: an answer is in the history too, and a bulk e-mail has a line in the history of every application of the parent it was about.
        var lines = history.ToLookup(row => row.EmailMessageId ?? row.Id);
        var answered = answers.Select(answer => answer.EmailMessageId).ToHashSet();
        List<MailThreadRow> sent = [.. answers, .. lines.Where(rows => !answered.Contains(rows.Key)).Select(rows => rows.MinBy(row => row.Id)!)];
        foreach (var message in sent)
        {
            message.HistoryIds = [.. lines[message.EmailMessageId ?? message.Id].Select(row => row.Id)];
        }

        return [.. received.Concat(sent)
            .OrderByDescending(row => row.At)
            .ThenByDescending(row => row.Source)
            .ThenByDescending(row => row.Id)];
    }

    public async Task<IReadOnlyList<InboundEmail>> GetReceivedAsync(Guid organizerId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default) =>
        ids.Count == 0 ? [] : await _context.InboundEmails.AsNoTracking().AsSplitQuery()
            .Include(e => e.Attachments)
            .Include(e => e.InboundMessage)
            .Include(e => e.ReplyDraft)
            .Where(e => e.OrganizerId == organizerId && ids.Contains(e.Id))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<InboundEmailReply>> GetAnswersAsync(Guid organizerId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default) =>
        ids.Count == 0 ? [] : await _context.InboundEmailReplies.AsNoTracking()
            .Include(r => r.Attachments)
            .Include(r => r.SentByUser)
            .Where(r => r.InboundEmail.OrganizerId == organizerId && ids.Contains(r.Id))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ApplicationEmailLog>> GetHistoryAsync(Guid organizerId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default) =>
        ids.Count == 0 ? [] : await _context.ApplicationEmailLogs.AsNoTracking()
            .Include(l => l.SentByUser)
            .Where(l => l.Application.Camp.OrganizerId == organizerId && ids.Contains(l.Id))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<(Guid ThreadId, string Subject)>> FindByCounterpartyAsync(
        Guid organizerId, string address, Guid exceptThreadId, int limit, CancellationToken cancellationToken = default)
    {
        var counterparty = address.Trim().ToLowerInvariant();
        if (counterparty.Length == 0)
        {
            return [];
        }

        // A verified contact mailbox may be shared by unrelated families. Exclude the whole thread, including replies and account copies.
        var privateThreads = History(new MailThreadScope(organizerId)).Where(l => l.ContactFingerprint != null).Select(l => l.ThreadKey);
        var received = await _context.InboundEmails.AsNoTracking()
            .Where(e => e.OrganizerId == organizerId && e.ThreadKey != exceptThreadId && e.FromAddress.ToLower() == counterparty
                && !privateThreads.Contains(e.ThreadKey))
            .OrderByDescending(e => e.ReceivedAt).ThenByDescending(e => e.Id)
            .Take(limit)
            .Select(e => new { e.ThreadKey, e.Subject, At = e.ReceivedAt })
            .ToListAsync(cancellationToken);
        var sent = await _context.ApplicationEmailLogs.AsNoTracking()
            .Where(l => l.Application.Camp.OrganizerId == organizerId && l.ThreadKey != exceptThreadId && l.Application.Parent.Email.ToLower() == counterparty
                && !privateThreads.Contains(l.ThreadKey))
            .OrderByDescending(l => l.SentAt).ThenByDescending(l => l.Id)
            .Take(limit)
            .Select(l => new { l.ThreadKey, l.Subject, At = l.SentAt })
            .ToListAsync(cancellationToken);

        return [.. received.Concat(sent).OrderByDescending(m => m.At).ThenByDescending(m => m.ThreadKey).Select(m => (m.ThreadKey, m.Subject))];
    }
}
