using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Tabormat.Infrastructure.Repositories;

public class OrganizerMailSettingsRepository : IOrganizerMailSettingsRepository
{
    private readonly TabormatDbContext _context;

    public OrganizerMailSettingsRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public Task<OrganizerMailSettings?> GetByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default) =>
        _context.OrganizerMailSettings.FirstOrDefaultAsync(s => s.OrganizerId == organizerId, cancellationToken);

    public Task<OrganizerMailSettings?> GetReadOnlyByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default) =>
        _context.OrganizerMailSettings.AsNoTracking().FirstOrDefaultAsync(s => s.OrganizerId == organizerId, cancellationToken);

    public async Task<bool> TryAddAsync(OrganizerMailSettings settings, CancellationToken cancellationToken = default)
    {
        _context.OrganizerMailSettings.Add(settings);
        try
        {
            await _context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // The row of the organizer is there already. The entity did not get in, so it is forgotten: the next save of this context must not insert it again.
            _context.Entry(settings).State = EntityState.Detached;
            return false;
        }
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) =>
        _context.SaveChangesAsync(cancellationToken);

    public Task<int> CountEmailsAwaitingSetupAsync(Guid organizerId, CancellationToken cancellationToken = default) =>
        _context.EmailOutboxMessages.CountAsync(m => m.AwaitsMailSetup && m.DeadAt == null && m.OrganizerId == organizerId, cancellationToken);

    public async Task<bool> MarkVerifiedAsync(Guid organizerId, OwnSmtpConnection tested, DateTime verifiedAt, CancellationToken cancellationToken = default)
    {
        var updated = await Stored(organizerId, tested).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.VerifiedAt, verifiedAt)
            .SetProperty(x => x.LastFailureAt, (DateTime?)null)
            .SetProperty(x => x.LastFailureCategory, (string?)null), cancellationToken);
        return updated == 1;
    }

    public async Task<bool> RecordTestFailureAsync(
        Guid organizerId, OwnSmtpConnection tested, string category, DateTime failedAt, CancellationToken cancellationToken = default)
    {
        var updated = await Stored(organizerId, tested).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.LastFailureAt, failedAt)
            .SetProperty(x => x.LastFailureCategory, category), cancellationToken);
        return updated == 1;
    }

    public async Task<bool> TryClaimNewMailNotificationAsync(
        Guid organizerId, DateTime now, TimeSpan minInterval, CancellationToken cancellationToken = default)
    {
        // One statement: a new row (the organizer never saved anything) is the defaults of the entity with the claim already in it; an existing
        // row is updated only while the notifications are on and the last one is old enough. Two claims at once meet on the unique index of the
        // organizer, and the one that loses re-evaluates the condition against what the winner wrote.
        var defaults = new OrganizerMailSettings { Id = Guid.NewGuid(), OrganizerId = organizerId, UpdatedAt = now };
        var security = defaults.Security.ToString();
        var replyMode = defaults.ReplyMode.ToString();
        var cutoff = now - minInterval;

        var claimed = await _context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "OrganizerMailSettings"
                ("Id", "OrganizerId", "Security", "ReplyMode", "NotifyOnNewMail", "LastNewMailNotifiedAt", "UpdatedAt")
            VALUES
                ({defaults.Id}, {organizerId}, {security}, {replyMode}, {defaults.NotifyOnNewMail}, {now}, {now})
            ON CONFLICT ("OrganizerId") DO UPDATE
                SET "LastNewMailNotifiedAt" = EXCLUDED."LastNewMailNotifiedAt"
                WHERE "OrganizerMailSettings"."NotifyOnNewMail"
                  AND ("OrganizerMailSettings"."LastNewMailNotifiedAt" IS NULL OR "OrganizerMailSettings"."LastNewMailNotifiedAt" <= {cutoff})
            """, cancellationToken);
        return claimed == 1;
    }

    public async Task ReleaseNewMailNotificationAsync(Guid organizerId, DateTime claimedAt, CancellationToken cancellationToken = default) =>
        await _context.OrganizerMailSettings
            .Where(s => s.OrganizerId == organizerId && s.LastNewMailNotifiedAt == claimedAt)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.LastNewMailNotifiedAt, (DateTime?)null), cancellationToken);

    // The settings of the organizer, but only while they still are the details that were tested.
    private IQueryable<OrganizerMailSettings> Stored(Guid organizerId, OwnSmtpConnection tested) =>
        _context.OrganizerMailSettings.Where(s =>
            s.OrganizerId == organizerId
            && s.Host == tested.Host
            && s.Port == tested.Port
            && s.Security == tested.Security
            && s.Username == tested.Username
            && s.PasswordCipher == tested.PasswordCipher
            && s.OwnFromEmail == tested.FromEmail);
}
