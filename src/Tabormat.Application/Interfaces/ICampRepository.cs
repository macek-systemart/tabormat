using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Interfaces;

public interface ICampRepository
{
    Task<bool> OwnsDistinctConsentRevisionsAsync(Guid organizerId, Guid[] revisionIds, CancellationToken cancellationToken);
    Task LoadPhotosAsync(Camp camp, CancellationToken cancellationToken);
    Task ExecuteWithMediaLockAsync(Guid campId, Func<Camp?, Task> action, CancellationToken cancellationToken);

    Task<Camp?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<Camp?> GetByIdWithOrganizerAsync(Guid id, CancellationToken cancellationToken = default);
    Task<(List<Camp> Items, int TotalCount)> GetByOrganizerIdAsync(Guid organizerId, int page, int pageSize, string sortBy, CancellationToken cancellationToken = default);
    Task<int> CountByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default);

    /// <summary>The events of the organizer that are not deleted and start from <paramref name="from"/> to <paramref name="to"/> (calendar dates, both included), the earliest first (D-124).</summary>
    Task<List<Camp>> GetStartingBetweenAsync(Guid organizerId, DateTime from, DateTime to, CancellationToken cancellationToken = default);
    Task<int> CountActiveCampsByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default);
    /// <summary>
    /// Počet obsazených míst: odeslané přihlášky ve stavu New, PendingCompletion nebo Approved a otevřené nabídky místa náhradníkovi, jejichž platnost
    /// neskončila (nabídka drží místo, D-129). Náhradník (Waitlisted) místo nedrží.
    /// </summary>
    Task<int> CountOccupiedPlacesAsync(Guid campId, CancellationToken cancellationToken = default);
    /// <summary>Má tábor aspoň jednu odeslanou přihlášku (v jakémkoli stavu)? Drafty se nepočítají.</summary>
    Task<bool> HasSubmittedApplicationsAsync(Guid campId, CancellationToken cancellationToken = default);
    /// <summary>
    /// Kolik náhradníků čeká a nemá otevřenou nabídku (tedy komu by pořadatel volné místo ještě mohl nabídnout, D-133). Otevřená nabídka je ta, která je Pending a jejíž platnost neskončila:
    /// náhradník s ní už místo drží; prošlá nabídka nedrží nic, takže ten náhradník se počítá zase.
    /// </summary>
    Task<int> CountWaitingWithoutOfferAsync(Guid campId, CancellationToken cancellationToken = default);
    /// <summary>
    /// Spustí <paramref name="action"/> v transakci se zámkem řádku tábora (SELECT ... FOR UPDATE), takže kontrola
    /// kapacity a následný zápis jsou pro jeden tábor serializované. Akce dostane, co tábor říká o místech <b>po získání zámku</b>
    /// (<see cref="CampLockState"/>): kapacitu z dřív načtené entity nesmí číst, pořadatel ji mohl mezitím snížit (D-133).
    /// </summary>
    Task ExecuteWithCampLockAsync(Guid campId, Func<CampLockState, Task> action, CancellationToken cancellationToken = default);
    Task<GenderBreakdownResponse> GetGenderBreakdownByCampIdAsync(Guid campId, CancellationToken cancellationToken = default);
    /// <summary>B-081: má tábor vlastní pole / požadované dokumenty (kroky průvodce přihláškou)?</summary>
    Task<(bool HasCustomFields, bool HasRequiredDocuments)> GetApplicationStepsAsync(Guid campId, CancellationToken cancellationToken = default);

    /// <summary>Whether the camp offers any transport (D-145): the wizard then has the step of the transport and the handover.</summary>
    Task<bool> HasTransportOptionsAsync(Guid campId, CancellationToken cancellationToken = default);
    /// <summary>Obsazená místa, nové přihlášky a pohlaví pro více táborů najednou (dva dotazy místo N+1).</summary>
    Task<Dictionary<Guid, CampApplicationStats>> GetApplicationStatsAsync(List<Guid> campIds, CancellationToken cancellationToken = default);
    Task<List<Camp>> GetCampsWithScheduledRegistrationAsync(CancellationToken cancellationToken = default);
    /// <summary>The events the public catalog offers; with <paramref name="organizerId"/> only those of that organizer (the demo), null = of every organizer.</summary>
    Task<(List<Camp> Items, int TotalCount)> GetPublicCampsAsync(
        string? search, int? minAge, int? maxAge, DateTime? dateFrom, DateTime? dateTo, string? location,
        int page, int pageSize, string sortBy, Guid? organizerId, CancellationToken cancellationToken = default);
    Task<(List<Camp> Items, int TotalCount)> GetParentCampsAsync(
        Guid parentId, bool reserved, string? search, int? minAge, int? maxAge, DateTime? dateFrom, DateTime? dateTo, string? location,
        int page, int pageSize, string sortBy, CancellationToken cancellationToken = default);
    /// <summary>
    /// The one event of the single event mode: among the non-deleted events of the organizer that do not end before <paramref name="today"/> (the current Prague
    /// calendar day at 00:00 labelled UTC, the shape the dates of an event are stored in), whatever the state of their registration and whether they have
    /// applications, the one that starts first (then the one created first). Null when there is none.
    /// </summary>
    Task<Camp?> GetSingleEventAsync(Guid organizerId, DateTime today, CancellationToken cancellationToken = default);
    Task<int> CountAllAsync(CancellationToken cancellationToken = default);
    /// <summary>
    /// Distinct types of the non-deleted events of one organizer, or of the whole platform when <paramref name="organizerId"/>
    /// is null (D-092: the menu and the summaries name themselves after them). Empty when there is no such event.
    /// </summary>
    Task<List<EventType>> GetEventTypesAsync(Guid? organizerId, CancellationToken cancellationToken = default);
    /// <summary>Distinct types of the events the public catalog offers (of one organizer, or of every organizer when <paramref name="organizerId"/> is null): non-deleted, registration open (D-092).</summary>
    Task<List<EventType>> GetPublicEventTypesAsync(Guid? organizerId, CancellationToken cancellationToken = default);
    Task<List<CampParentInfoAttachment>> GetParentInfoAttachmentsAsync(Guid campId, CancellationToken cancellationToken = default);
    Task<CampParentInfoAttachment?> GetParentInfoAttachmentAsync(Guid campId, Guid attachmentId, CancellationToken cancellationToken = default);
    void AddParentInfoAttachment(CampParentInfoAttachment attachment);
    void RemoveParentInfoAttachment(CampParentInfoAttachment attachment);

    Task<Camp> AddAsync(Camp camp, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
