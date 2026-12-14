using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Interfaces;

/// <summary>The transport options of an event and the transport and handover of the child of an application (D-145, D-146).</summary>
public interface ILogisticsRepository
{
    /// <summary>The options of an event, by direction and time (the way there first).</summary>
    Task<List<CampTransportOption>> GetOptionsByCampIdAsync(Guid campId, CancellationToken cancellationToken = default);

    Task<CampTransportOption?> GetOptionByIdAsync(Guid optionId, CancellationToken cancellationToken = default);

    Task<int> CountOptionsAsync(Guid campId, CancellationToken cancellationToken = default);

    /// <summary>Whether the event offers any transport (a gap of the readiness is only possible where it does).</summary>
    Task<bool> HasOptionsAsync(Guid campId, CancellationToken cancellationToken = default);

    /// <summary>How many applications chose each option of the event (as the way there or the way back): option id to count.</summary>
    Task<Dictionary<Guid, int>> CountChosenByOptionAsync(Guid campId, CancellationToken cancellationToken = default);

    /// <summary>Whether any application chose the option; the foreign key refuses the delete, the service says why first.</summary>
    Task<bool> IsOptionChosenAsync(Guid optionId, CancellationToken cancellationToken = default);

    Task AddOptionAsync(CampTransportOption option, CancellationToken cancellationToken = default);

    void RemoveOption(CampTransportOption option);

    /// <summary>The logistics of an application with its adults (tracked), or null where the parent never saved anything of it.</summary>
    Task<ApplicationLogistics?> GetByApplicationIdAsync(Guid applicationId, CancellationToken cancellationToken = default);

    /// <summary>The logistics of the applications (no adults, not tracked): application id to the row; an application the parent never saved anything of is not in it.</summary>
    Task<Dictionary<Guid, ApplicationLogistics>> GetByApplicationIdsAsync(IReadOnlyCollection<Guid> applicationIds, CancellationToken cancellationToken = default);

    Task AddAsync(ApplicationLogistics logistics, CancellationToken cancellationToken = default);

    /// <summary>Replaces the adults of the logistics with <paramref name="persons"/> (new rows; the old ones are removed). Nothing is saved here.</summary>
    void ReplacePersons(ApplicationLogistics logistics, IReadOnlyList<AuthorizedPickupPerson> persons);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
