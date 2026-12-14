using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;

namespace Tabormat.Tests.TestDoubles;

/// <summary>
/// The row of one organizer in memory, with the conditional claim of the notification as the repository makes it in one statement
/// (the real statement is tested against PostgreSQL in <c>InboxNotificationTests</c> of the integration tests; EF InMemory cannot run it).
/// </summary>
public sealed class InMemoryMailSettingsRepository : IOrganizerMailSettingsRepository
{
    public OrganizerMailSettings? Stored { get; set; }

    /// <summary>How many times the right to notify was claimed with success.</summary>
    public int Claims { get; private set; }

    public Task<OrganizerMailSettings?> GetByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Stored);

    public Task<OrganizerMailSettings?> GetReadOnlyByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Stored);

    public Task<bool> TryAddAsync(OrganizerMailSettings settings, CancellationToken cancellationToken = default)
    {
        if (Stored is not null)
        {
            return Task.FromResult(false);
        }

        Stored = settings;
        return Task.FromResult(true);
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task<int> CountEmailsAwaitingSetupAsync(Guid organizerId, CancellationToken cancellationToken = default) => Task.FromResult(0);

    public Task<bool> MarkVerifiedAsync(Guid organizerId, OwnSmtpConnection tested, DateTime verifiedAt, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<bool> RecordTestFailureAsync(
        Guid organizerId, OwnSmtpConnection tested, string category, DateTime failedAt, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<bool> TryClaimNewMailNotificationAsync(
        Guid organizerId, DateTime now, TimeSpan minInterval, CancellationToken cancellationToken = default)
    {
        if (Stored is null)
        {
            Stored = new OrganizerMailSettings { Id = Guid.NewGuid(), OrganizerId = organizerId, LastNewMailNotifiedAt = now, UpdatedAt = now };
        }
        else if (!Stored.NotifyOnNewMail || (Stored.LastNewMailNotifiedAt is { } last && last > now - minInterval))
        {
            return Task.FromResult(false);
        }
        else
        {
            Stored.LastNewMailNotifiedAt = now;
        }

        Claims++;
        return Task.FromResult(true);
    }

    public Task ReleaseNewMailNotificationAsync(Guid organizerId, DateTime claimedAt, CancellationToken cancellationToken = default)
    {
        if (Stored is { } stored && stored.LastNewMailNotifiedAt == claimedAt)
        {
            stored.LastNewMailNotifiedAt = null;
        }

        return Task.CompletedTask;
    }
}
