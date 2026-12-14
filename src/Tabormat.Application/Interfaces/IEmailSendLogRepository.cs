using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

public interface IEmailSendLogRepository
{
    Task<EmailSendLog> AddAsync(EmailSendLog log, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
