using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

public interface IInvoiceRepository
{
    Task<Invoice?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<Invoice?> GetByIdWithApplicationAsync(Guid id, CancellationToken cancellationToken = default);
    /// <summary>
    /// Atomically reserves the next value of a numbering counter (InvoiceNumberCounters, D-017): the last value + 1, but at
    /// least <paramref name="minimum"/> (a skip over numbers already taken, D-054). Concurrent callers never get the same
    /// value. A counter used for the first time continues after <paramref name="highestStoredValue"/> (the highest
    /// sequence of the series among stored invoices).
    /// </summary>
    Task<int> ReserveCounterValueAsync(string seriesKey, Func<CancellationToken, Task<int>> highestStoredValue, int minimum = 1,
        CancellationToken cancellationToken = default);

    /// <summary>Last reserved value of a numbering counter, or null when the counter was never used.</summary>
    Task<int?> GetCounterValueAsync(string seriesKey, CancellationToken cancellationToken = default);

    /// <summary>Sets the last value of a numbering counter (the organizer sets the next number of a series, D-054).</summary>
    Task SetCounterValueAsync(string seriesKey, int lastValue, CancellationToken cancellationToken = default);

    /// <summary>Numbers of all invoices of the organizer (any camp and status): the numbers its series must not repeat (D-054).</summary>
    Task<List<string>> GetInvoiceNumbersOfOrganizerAsync(Guid organizerId, CancellationToken cancellationToken = default);

    /// <summary>Whether an invoice of the organizer (any status) already has the number (unique per organizer, D-054).</summary>
    Task<bool> InvoiceNumberExistsAsync(Guid organizerId, string invoiceNumber, CancellationToken cancellationToken = default);

    /// <summary>Atomically reserves the next variable-symbol sequence of the year (see VariableSymbol.ForInvoice).</summary>
    Task<int> ReserveVariableSymbolSequenceAsync(int year, CancellationToken cancellationToken = default);

    /// <summary>
    /// Number of a non-cancelled invoice of the organizer (any of its camps) that carries the variable symbol, or null.
    /// Leading zeros do not count ("0123" is "123", banks take them as one symbol, B-016).
    /// <paramref name="excludeInvoiceId"/> (the invoice being replaced) is ignored.
    /// </summary>
    Task<string?> FindActiveInvoiceNumberByVariableSymbolAsync(Guid organizerId, string variableSymbol, Guid? excludeInvoiceId,
        CancellationToken cancellationToken = default);
    Task<bool> ExistsByApplicationIdAsync(Guid applicationId, CancellationToken cancellationToken = default);
    Task<Invoice?> GetActiveByApplicationIdAsync(Guid applicationId, CancellationToken cancellationToken = default);
    /// <summary>
    /// Sent and partially paid invoices due before the given instant, except invoices of cancelled applications and
    /// invoices with nothing to pay (D-052, D-053).
    /// </summary>
    Task<List<Invoice>> GetSentInvoicesBeforeDueDateAsync(DateTime dueDate, CancellationToken cancellationToken = default);
    Task<List<Invoice>> GetByApplicationIdsAsync(List<Guid> applicationIds, CancellationToken cancellationToken = default);
    /// <summary>Počet vystavených, odeslaných, částečně uhrazených a po splatnosti faktur (neuhrazených) za tábory pořadatele, bez zrušených přihlášek.</summary>
    Task<int> CountUnpaidByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Neuhrazené faktury všech táborů pořadatele (přehled napříč tábory, B-032) s přihláškou a táborem; stejný výběr
    /// jako <see cref="CountUnpaidByOrganizerIdAsync"/>. <paramref name="campId"/> zúží výběr na jeden tábor pořadatele
    /// (cizí tábor nic nevrátí). Řazení <c>dueDate</c>, <c>camp</c> (s příponou <c>_desc</c> sestupně), výchozí
    /// nejdřív splatné.
    /// </summary>
    Task<(List<Invoice> Items, int TotalCount)> GetUnpaidByOrganizerIdAsync(
        Guid organizerId,
        Guid? campId,
        int page,
        int pageSize,
        string? sortBy,
        CancellationToken cancellationToken = default);
    Task<(List<Invoice> Items, int TotalCount)> GetByCampIdAsync(Guid campId, string? status, bool? isPaid, bool overdueOnly, int page, int pageSize, string sortBy, CancellationToken cancellationToken = default);
    Task<Invoice> AddAsync(Invoice invoice, CancellationToken cancellationToken = default);

    /// <summary>Stops tracking an invoice whose save failed, so a later SaveChanges in the same scope does not retry it.</summary>
    void Detach(Invoice invoice);
    /// <summary>
    /// Saves the changes. Throws <see cref="InvoiceNumberTakenException"/> when a new invoice got a number that another
    /// invoice of the organizer took in the meantime (unique index organizer + number, D-054).
    /// </summary>
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
