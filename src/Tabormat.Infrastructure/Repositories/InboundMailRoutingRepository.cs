using Microsoft.EntityFrameworkCore;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Infrastructure.Data;

namespace Tabormat.Infrastructure.Repositories;

/// <summary>
/// The lookups that assign a stored inbound message to a camp and an application (E2c, D-096). Every query is bound to the organizer
/// through the camp (<c>Camp.OrganizerId</c>), and a deleted camp is never matched.
/// </summary>
public class InboundMailRoutingRepository : IInboundMailRoutingRepository
{
    private readonly TabormatDbContext _context;

    public InboundMailRoutingRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<InboundApplicationRef>> FindApplicationsBySentMessagesAsync(
        Guid organizerId,
        IReadOnlyCollection<Guid> emailMessageIds,
        IReadOnlyCollection<string> providerMessageIds,
        CancellationToken cancellationToken = default)
    {
        var answers = await _context.InboundEmailReplies
            .AsNoTracking()
            .Where(reply => emailMessageIds.Contains(reply.EmailMessageId)
                && reply.InboundEmail.OrganizerId == organizerId && reply.InboundEmail.Application != null
                && reply.InboundEmail.Application.Camp.OrganizerId == organizerId && reply.InboundEmail.Application.Camp.DeletedAt == null)
            .Select(reply => new
            {
                reply.EmailMessageId, reply.Recipient, ParentEmail = reply.InboundEmail.Application!.Parent.Email, ApplicationId = reply.InboundEmail.Application.Id, reply.InboundEmail.Application.CampId
            })
            .ToListAsync(cancellationToken);
        var answered = answers.Select(answer => answer.EmailMessageId).ToHashSet();
        var ofHistory = await _context.ApplicationEmailLogs
            .AsNoTracking()
            .Where(log => ((log.EmailMessageId != null && emailMessageIds.Contains(log.EmailMessageId.Value))
                    || (log.ProviderMessageId != null && providerMessageIds.Contains(log.ProviderMessageId)))
                && log.Application.Camp.OrganizerId == organizerId && log.Application.Camp.DeletedAt == null)
            .Select(log => new { log.EmailMessageId, log.ApplicationId, log.Application.CampId })
            .ToListAsync(cancellationToken);

        // The Reply-To of a message is the sender's choice: an answer that went to anybody but the parent's account ties nothing to the application (D-121), the same rule as its line of the history.
        return [.. answers
            .Where(answer => AccountEmail.Normalize(answer.Recipient) == AccountEmail.Normalize(answer.ParentEmail))
            .Select(answer => new InboundApplicationRef(answer.ApplicationId, answer.CampId))
            .Concat(ofHistory
                .Where(log => log.EmailMessageId is not { } id || !answered.Contains(id))
                .Select(log => new InboundApplicationRef(log.ApplicationId, log.CampId)))
            .Distinct()];
    }

    public async Task<IReadOnlyList<KnownThreadMessage>> FindThreadsAsync(
        Guid organizerId,
        IReadOnlyCollection<string> messageIds,
        IReadOnlyCollection<Guid> emailMessageIds,
        IReadOnlyCollection<string> providerMessageIds,
        CancellationToken cancellationToken = default)
    {
        var received = await _context.InboundEmails
            .AsNoTracking()
            .Where(e => e.OrganizerId == organizerId && e.MessageIdHeader != null && messageIds.Contains(e.MessageIdHeader))
            .Select(e => new KnownThreadMessage(e.MessageIdHeader, null, null, e.ThreadKey))
            .ToListAsync(cancellationToken);
        var answers = emailMessageIds.Count == 0 ? [] : await _context.InboundEmailReplies
            .AsNoTracking()
            .Where(r => r.InboundEmail.OrganizerId == organizerId && emailMessageIds.Contains(r.EmailMessageId))
            .Select(r => new KnownThreadMessage(null, r.EmailMessageId, null, r.InboundEmail.ThreadKey))
            .ToListAsync(cancellationToken);
        var ofHistory = emailMessageIds.Count == 0 && providerMessageIds.Count == 0 ? [] : await _context.ApplicationEmailLogs
            .AsNoTracking()
            .Where(log => log.Application.Camp.OrganizerId == organizerId
                && ((log.EmailMessageId != null && emailMessageIds.Contains(log.EmailMessageId.Value))
                    || (log.ProviderMessageId != null && providerMessageIds.Contains(log.ProviderMessageId))))
            .Select(log => new KnownThreadMessage(null, log.EmailMessageId, log.ProviderMessageId, log.ThreadKey))
            .Distinct()
            .ToListAsync(cancellationToken);

        return [.. received, .. answers, .. ofHistory];
    }

    public async Task<IReadOnlySet<Guid>> FindLiveCampIdsAsync(
        Guid organizerId, IReadOnlyCollection<Guid> campIds, CancellationToken cancellationToken = default) =>
        (await _context.Camps
            .AsNoTracking()
            .Where(c => campIds.Contains(c.Id) && c.OrganizerId == organizerId && c.DeletedAt == null)
            .Select(c => c.Id)
            .ToListAsync(cancellationToken))
        .ToHashSet();
}
