using Microsoft.EntityFrameworkCore;
using Tabormat.Application.Interfaces;
using Tabormat.Infrastructure.Data;

namespace Tabormat.Infrastructure.Services;

/// <inheritdoc cref="IUnitOfWork"/>
public class UnitOfWork : IUnitOfWork
{
    private readonly TabormatDbContext _dbContext;
    private readonly IEmailOutboxSignal _outboxSignal;

    public UnitOfWork(TabormatDbContext dbContext, IEmailOutboxSignal outboxSignal)
    {
        _dbContext = dbContext;
        _outboxSignal = outboxSignal;
    }

    public async Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default)
    {
        // An open transaction is joined and its owner commits.
        if (_dbContext.Database.CurrentTransaction is not null)
            return await action(cancellationToken);

        T result;
        await using (var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken))
        {
            result = await action(cancellationToken);
            // Not the caller's token: the work is done, an aborted request must not drop it (nor its e-mails).
            await transaction.CommitAsync(CancellationToken.None);
        }

        // The outbox rows of this transaction are visible to the dispatcher only now.
        _outboxSignal.Notify();
        return result;
    }
}
