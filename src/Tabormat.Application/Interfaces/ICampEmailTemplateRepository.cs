using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

public interface ICampEmailTemplateRepository
{
    Task<List<CampEmailTemplate>> GetByCampIdAsync(Guid campId, CancellationToken cancellationToken = default);
    Task<CampEmailTemplate?> GetByCampIdAndTemplateIdAsync(Guid campId, Guid emailTemplateId, CancellationToken cancellationToken = default);
    Task<CampEmailTemplate> AddAsync(CampEmailTemplate campEmailTemplate, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
    void Remove(CampEmailTemplate campEmailTemplate);
}
