using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

public interface IEmailTemplateRepository
{
    Task<List<EmailTemplate>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<EmailTemplate?> GetByCodeAsync(string code, CancellationToken cancellationToken = default);
}
