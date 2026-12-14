using Microsoft.EntityFrameworkCore;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.Repositories;

public class OrganizerMailboxRepository : IOrganizerMailboxRepository
{
    private readonly TabormatDbContext _context;

    public OrganizerMailboxRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public Task<OrganizerMailbox?> GetByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default) =>
        _context.OrganizerMailboxes.FirstOrDefaultAsync(m => m.OrganizerId == organizerId, cancellationToken);

    public Task<OrganizerMailbox?> GetReadOnlyByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default) =>
        _context.OrganizerMailboxes.AsNoTracking().FirstOrDefaultAsync(m => m.OrganizerId == organizerId, cancellationToken);

    public async Task AddAsync(OrganizerMailbox mailbox, CancellationToken cancellationToken = default) =>
        await _context.OrganizerMailboxes.AddAsync(mailbox, cancellationToken);

    public async Task<bool> DeleteByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default) =>
        await _context.OrganizerMailboxes.Where(m => m.OrganizerId == organizerId).ExecuteDeleteAsync(cancellationToken) > 0;

    public async Task SaveChangesClearingSeenUidsAsync(Guid mailboxId, CancellationToken cancellationToken = default)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        await _context.OrganizerMailboxSeenUids.Where(u => u.MailboxId == mailboxId).ExecuteDeleteAsync(cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) =>
        _context.SaveChangesAsync(cancellationToken);

    public async Task<bool> MarkVerifiedAsync(
        Guid organizerId, MailboxTestedDetails tested, DateTime verifiedAt, MailboxBaseline? baseline, CancellationToken cancellationToken = default)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

        // A passed test ends the failures of a mailbox the platform has not switched off. A switched off one (DisabledReason) keeps the reason, the failure it
        // stopped on and the count: the reason is what lets the organizer's switching it on go on from where it was, and a test that cleared it would make
        // the next switching on a start from zero (the mail that came meanwhile would be lost).
        var updated = await Stored(organizerId, tested).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.VerifiedAt, verifiedAt)
            .SetProperty(x => x.LastErrorCategory, x => x.DisabledReason == null ? null : x.LastErrorCategory)
            .SetProperty(x => x.ConsecutiveFailures, x => x.DisabledReason == null ? 0 : x.ConsecutiveFailures), cancellationToken);
        if (updated != 1)
        {
            return false;
        }

        if (baseline is not null)
        {
            // The starting point is recorded once, for the enabled mailbox that has none; a test of a mailbox that is downloaded already must not move it.
            var recorded = await Stored(organizerId, tested)
                .Where(m => m.Enabled && m.BaselineAt == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.BaselineAt, verifiedAt)
                    .SetProperty(x => x.UidValidity, baseline.UidValidity)
                    .SetProperty(x => x.LastUid, baseline.LastUid)
                    .SetProperty(x => x.NextPollAt, (DateTime?)null), cancellationToken);

            if (recorded == 1 && tested.Protocol == MailboxProtocol.Pop3 && baseline.Uidls.Count > 0)
            {
                var mailboxId = await _context.OrganizerMailboxes
                    .Where(m => m.OrganizerId == organizerId)
                    .Select(m => m.Id)
                    .SingleAsync(cancellationToken);
                await _context.OrganizerMailboxSeenUids.Where(u => u.MailboxId == mailboxId).ExecuteDeleteAsync(cancellationToken);
                var uidls = baseline.Uidls.ToArray();
                await _context.Database.ExecuteSqlInterpolatedAsync(
                    $"""
                    INSERT INTO "OrganizerMailboxSeenUids" ("MailboxId", "Uidl", "SeenAt")
                    SELECT {mailboxId}, u, {verifiedAt} FROM unnest({uidls}::text[]) AS u
                    ON CONFLICT DO NOTHING
                    """,
                    cancellationToken);
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<bool> RecordTestFailureAsync(
        Guid organizerId, MailboxTestedDetails tested, string category, CancellationToken cancellationToken = default)
    {
        var updated = await Stored(organizerId, tested).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.LastErrorCategory, category), cancellationToken);
        return updated == 1;
    }

    public async Task<bool> RequestPollAsync(Guid organizerId, DateTime now, CancellationToken cancellationToken = default)
    {
        var updated = await _context.OrganizerMailboxes
            .Where(m => m.OrganizerId == organizerId && m.Enabled && m.VerifiedAt != null && m.BaselineAt != null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.NextPollAt, now), cancellationToken);
        return updated == 1;
    }

    // The mailbox of the organizer, but only while it still has the details that were tested.
    private IQueryable<OrganizerMailbox> Stored(Guid organizerId, MailboxTestedDetails tested) =>
        _context.OrganizerMailboxes.Where(m =>
            m.OrganizerId == organizerId
            && m.Protocol == tested.Protocol
            && m.Host == tested.Host
            && m.Port == tested.Port
            && m.Security == tested.Security
            && m.Username == tested.Username
            && m.Folder == tested.Folder
            && m.PasswordCipher == tested.PasswordCipher);
}
