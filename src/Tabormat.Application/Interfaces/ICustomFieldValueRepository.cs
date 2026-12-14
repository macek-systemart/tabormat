using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

public interface ICustomFieldValueRepository
{
    Task<List<CustomFieldValue>> GetByApplicationIdAsync(Guid applicationId, CancellationToken cancellationToken = default);
    Task<List<CustomFieldValue>> GetByApplicationIdsAsync(List<Guid> applicationIds, CancellationToken cancellationToken = default);
    Task<List<CustomFieldValue>> GetByApplicationIdWithFieldAsync(Guid applicationId, CancellationToken cancellationToken = default);
    Task<List<CustomFieldValue>> GetByApplicationIdsWithFieldAsync(List<Guid> applicationIds, CancellationToken cancellationToken = default);
    Task<CustomFieldValue?> GetByApplicationAndFieldAsync(Guid applicationId, Guid customFieldId, CancellationToken cancellationToken = default);
    Task<CustomFieldValue> AddAsync(CustomFieldValue value, CancellationToken cancellationToken = default);
    void Remove(CustomFieldValue value);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
