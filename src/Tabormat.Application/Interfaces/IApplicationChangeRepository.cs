using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Interfaces;

/// <summary>The history of the changes of a sent application and the requests of a parent to correct its core (D-144).</summary>
public interface IApplicationChangeRepository
{
    /// <summary>Adds the rows of the history; persisted by <see cref="SaveChangesAsync"/> together with the change they describe.</summary>
    Task AddLogsAsync(IEnumerable<ApplicationChangeLog> logs, CancellationToken cancellationToken = default);

    /// <summary>The history of an application, the newest change first.</summary>
    Task<List<ApplicationChangeLog>> GetLogsByApplicationIdAsync(Guid applicationId, CancellationToken cancellationToken = default);

    /// <summary>The changes nobody has been told about yet and that were made before <paramref name="changedBefore"/> (the digest), oldest first, with the application, its event and organizer loaded.</summary>
    Task<List<ApplicationChangeLog>> GetUnnotifiedAsync(DateTime changedBefore, int take, CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks the rows as told about, only those nobody has marked yet (a conditional update, so two instances do not both send the same digest); returns how many this call marked. A caller that gets
    /// fewer than it asked for leaves the sending to the one that marked the rest.
    /// </summary>
    Task<int> MarkNotifiedAsync(IReadOnlyCollection<Guid> ids, DateTime now, CancellationToken cancellationToken = default);

    Task AddRequestAsync(ApplicationChangeRequest request, CancellationToken cancellationToken = default);

    /// <summary>A request with its application, event and organizer loaded (the decision needs all three).</summary>
    Task<ApplicationChangeRequest?> GetRequestByIdAsync(Guid requestId, CancellationToken cancellationToken = default);

    /// <summary>The requests of one application, the newest first.</summary>
    Task<List<ApplicationChangeRequest>> GetRequestsByApplicationIdAsync(Guid applicationId, CancellationToken cancellationToken = default);

    Task<bool> HasPendingRequestAsync(Guid applicationId, CancellationToken cancellationToken = default);

    /// <summary>The requests of one event (all or one status), the waiting ones oldest first and the decided ones newest first, with the application loaded.</summary>
    Task<(List<ApplicationChangeRequest> Items, int TotalCount)> GetRequestsByCampIdAsync(
        Guid campId, ChangeRequestStatus? status, int page, int pageSize, CancellationToken cancellationToken = default);

    /// <summary>The waiting requests of all the events of an organizer (or one of them), the longest waiting first, with the application loaded.</summary>
    Task<(List<ApplicationChangeRequest> Items, int TotalCount)> GetPendingByOrganizerIdAsync(
        Guid organizerId, Guid? campId, int page, int pageSize, CancellationToken cancellationToken = default);

    /// <summary>How many requests wait across all the events of an organizer (the dashboard tile).</summary>
    Task<int> CountPendingByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default);

    /// <summary>How many requests wait for each of the events (events with none are not in the result).</summary>
    Task<Dictionary<Guid, int>> CountPendingByCampIdsAsync(IReadOnlyCollection<Guid> campIds, CancellationToken cancellationToken = default);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
