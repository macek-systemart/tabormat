namespace Tabormat.Application.Interfaces;

/// <summary>
/// Jedna databázová transakce kolem změny dat a e-mailů, které změna zařadí (D-023). Outbox
/// (<see cref="IEmailQueueService"/>) ukládá přes stejný DbContext, takže se potvrdí obojí, nebo nic.
/// </summary>
public interface IUnitOfWork
{
    /// <summary>
    /// Spustí akci v jedné transakci a po jejím doběhnutí ji potvrdí; výjimka vrátí všechny její zápisy. Uvnitř už
    /// otevřené transakce akci jen spustí a o potvrzení rozhodne vnější transakce.
    /// </summary>
    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default);
}
