using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

public interface ICustomFieldRepository
{
    Task<CustomField?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<CustomField?> GetByIdWithOptionsAsync(Guid id, CancellationToken cancellationToken = default);
    Task<List<CustomField>> GetByCampIdAsync(Guid campId, CancellationToken cancellationToken = default);

    /// <summary>The required questions of several events in one query (the readiness of applications, D-124).</summary>
    Task<List<CustomField>> GetRequiredByCampIdsAsync(IReadOnlyCollection<Guid> campIds, CancellationToken cancellationToken = default);
    Task<List<CustomField>> GetByCampIdWithOptionsAsync(Guid campId, CancellationToken cancellationToken = default);
    Task<CustomField> AddAsync(CustomField customField, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
    void Remove(CustomField customField);
    Task<bool> HasValuesAsync(Guid customFieldId, CancellationToken cancellationToken = default);
}
