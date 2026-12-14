using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;

namespace Tabormat.Infrastructure.Services;

/// <summary>Uloží žádost o reset hesla do <c>PasswordResetRequests</c>; zpracuje ji <see cref="PasswordResetRequestProcessor"/>.</summary>
public sealed class PasswordResetRequestStore : IPasswordResetRequestStore
{
    private readonly TabormatDbContext _db;
    private readonly IPasswordResetRequestSignal _signal;
    private readonly TimeProvider _timeProvider;

    public PasswordResetRequestStore(TabormatDbContext db, IPasswordResetRequestSignal signal, TimeProvider timeProvider)
    {
        _db = db;
        _signal = signal;
        _timeProvider = timeProvider;
    }

    public async Task AddAsync(string email, CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        _db.PasswordResetRequests.Add(new PasswordResetRequest
        {
            Id = Guid.NewGuid(),
            Email = email,
            RequestedAt = now,
            NextAttemptAt = now,
        });
        await _db.SaveChangesAsync(cancellationToken);
        _signal.Notify();
    }
}
