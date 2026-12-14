using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

public interface ICampRequiredDocumentRepository
{
    Task<CampRequiredDocument?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<List<CampRequiredDocument>> GetByCampIdAsync(Guid campId, CancellationToken cancellationToken = default);

    /// <summary>The required documents of several events in one query (the readiness of applications, D-124).</summary>
    Task<List<CampRequiredDocument>> GetByCampIdsAsync(IReadOnlyCollection<Guid> campIds, CancellationToken cancellationToken = default);
    /// <summary>Nahrál už k požadavku některý rodič dokument? (FK z ApplicationDocument je Restrict.)</summary>
    Task<bool> HasUploadedDocumentsAsync(Guid requiredDocumentId, CancellationToken cancellationToken = default);
    Task<CampRequiredDocument> AddAsync(CampRequiredDocument document, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
    void Remove(CampRequiredDocument document);
}
