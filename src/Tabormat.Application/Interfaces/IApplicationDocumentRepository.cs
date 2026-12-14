using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Interfaces;

public interface IApplicationDocumentRepository
{
    Task<ApplicationDocument?> GetByApplicationAndRequiredDocumentAsync(
        Guid applicationId,
        Guid requiredDocumentId,
        ApplicationDocumentStatus? status = null,
        CancellationToken cancellationToken = default);

    Task<ApplicationDocument?> GetByIdWithNavigationAsync(Guid documentId, CancellationToken cancellationToken = default);

    Task<List<ApplicationDocument>> GetByApplicationIdAsync(Guid applicationId, CancellationToken cancellationToken = default);

    /// <summary>The documents of several applications in one query (the readiness of an event, D-124), newest upload first.</summary>
    /// <summary>
    /// The documents of the applications of one parent account that were not rejected, newest first, with the required document, the application and its camp (the candidates of the reuse, D-140).
    /// <paramref name="exceptApplicationId"/> leaves out the application the document is wanted for.
    /// </summary>
    Task<List<ApplicationDocument>> GetReusableOfParentAsync(Guid parentId, Guid? exceptApplicationId, CancellationToken cancellationToken = default);

    Task<List<ApplicationDocument>> GetByApplicationIdsAsync(IReadOnlyCollection<Guid> applicationIds, CancellationToken cancellationToken = default);

    Task<int> CountByOrganizerIdAndStatusAsync(Guid organizerId, ApplicationDocumentStatus status, CancellationToken cancellationToken = default);

    /// <summary>
    /// Dokumenty odeslaných přihlášek všech táborů pořadatele v daném stavu (fronta ke kontrole, B-032) s přihláškou,
    /// táborem a dokumentem tábora; stejný výběr jako <see cref="CountByOrganizerIdAndStatusAsync"/>.
    /// <paramref name="campId"/> zúží výběr na jeden tábor pořadatele (cizí tábor nic nevrátí). Řazení
    /// <c>uploadedAt</c>, <c>camp</c> (s příponou <c>_desc</c> sestupně), výchozí nejdéle čekající.
    /// </summary>
    Task<(List<ApplicationDocument> Items, int TotalCount)> GetByOrganizerIdAndStatusAsync(
        Guid organizerId,
        ApplicationDocumentStatus status,
        Guid? campId,
        int page,
        int pageSize,
        string? sortBy,
        CancellationToken cancellationToken = default);
    Task<ApplicationDocument> AddAsync(ApplicationDocument document, CancellationToken cancellationToken = default);

    /// <summary>Marks the document for deletion; persisted by <see cref="SaveChangesAsync"/>.</summary>
    void Remove(ApplicationDocument document);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
