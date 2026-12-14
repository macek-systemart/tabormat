using Tabormat.Application.Interfaces;

namespace Tabormat.Tests.TestDoubles;

/// <summary>
/// <see cref="IUnitOfWork"/> bez databáze: akci spustí přímo (Moq by delegát nespustil a služba by nic neudělala).
/// Že změna i e-mail jsou v jedné transakci, ověřují integrační testy (EmailOutboxAtomicityTests) nad PostgreSQL.
/// </summary>
public sealed class PassThroughUnitOfWork : IUnitOfWork
{
    public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) =>
        action(cancellationToken);
}
