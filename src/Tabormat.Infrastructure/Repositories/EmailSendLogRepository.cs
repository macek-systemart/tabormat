using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;

namespace Tabormat.Infrastructure.Repositories;

public class EmailSendLogRepository : IEmailSendLogRepository
{
    private readonly TabormatDbContext _context;

    public EmailSendLogRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public async Task<EmailSendLog> AddAsync(EmailSendLog log, CancellationToken cancellationToken = default)
    {
        await _context.EmailSendLogs.AddAsync(log, cancellationToken);
        return log;
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await _context.SaveChangesAsync(cancellationToken);
    }
}
