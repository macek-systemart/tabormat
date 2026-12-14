using Microsoft.EntityFrameworkCore;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;

namespace Tabormat.Infrastructure.Repositories;

public class EmailVerificationCodeRepository : IEmailVerificationCodeRepository
{
    private readonly TabormatDbContext _context;

    public EmailVerificationCodeRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public Task<int> CountCreatedSinceAsync(Guid userId, DateTime since, CancellationToken cancellationToken = default) =>
        _context.EmailVerificationCodes.CountAsync(c => c.UserId == userId && c.CreatedAt > since, cancellationToken);

    public Task<EmailVerificationCode?> GetLatestOpenAsync(Guid userId, CancellationToken cancellationToken = default) =>
        _context.EmailVerificationCodes
            .AsNoTracking()
            .Where(c => c.UserId == userId && c.UsedAt == null && c.RevokedAt == null)
            .OrderByDescending(c => c.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public Task RevokeOpenAsync(Guid userId, DateTime now, CancellationToken cancellationToken = default) =>
        _context.EmailVerificationCodes
            .Where(c => c.UserId == userId && c.UsedAt == null && c.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.RevokedAt, now), cancellationToken);

    public async Task<bool> TryReserveAttemptAsync(Guid codeId, int maxAttempts, DateTime now, CancellationToken cancellationToken = default)
    {
        var affected = await _context.EmailVerificationCodes
            .Where(c => c.Id == codeId && c.UsedAt == null && c.RevokedAt == null && c.ExpiresAt > now && c.Attempts < maxAttempts)
            .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.Attempts, c => c.Attempts + 1), cancellationToken);
        return affected == 1;
    }

    public async Task<bool> TryMarkUsedAsync(Guid codeId, DateTime now, CancellationToken cancellationToken = default)
    {
        var affected = await _context.EmailVerificationCodes
            .Where(c => c.Id == codeId && c.UsedAt == null && c.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.UsedAt, now), cancellationToken);
        return affected == 1;
    }

    public async Task AddAsync(EmailVerificationCode code, CancellationToken cancellationToken = default) =>
        await _context.EmailVerificationCodes.AddAsync(code, cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) =>
        _context.SaveChangesAsync(cancellationToken);
}
