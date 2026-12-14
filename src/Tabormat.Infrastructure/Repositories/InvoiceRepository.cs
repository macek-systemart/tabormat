using Tabormat.Shared.Enums;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Tabormat.Infrastructure.Repositories;

public class InvoiceRepository : IInvoiceRepository
{
    private readonly TabormatDbContext _context;

    public InvoiceRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public async Task<Invoice?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return await _context.Invoices
            .FirstOrDefaultAsync(i => i.Id == id, cancellationToken);
    }

    public async Task<Invoice?> GetByIdWithApplicationAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return await _context.Invoices
            .Include(i => i.Application)
                .ThenInclude(a => a.Camp)
                    .ThenInclude(c => c.Organizer)
            .Include(i => i.Application)
                .ThenInclude(a => a.Parent)
            .FirstOrDefaultAsync(i => i.Id == id, cancellationToken);
    }

    public Task<int> ReserveCounterValueAsync(string seriesKey, Func<CancellationToken, Task<int>> highestStoredValue,
        int minimum = 1, CancellationToken cancellationToken = default) =>
        ReserveAsync(seriesKey, () => highestStoredValue(cancellationToken), minimum, cancellationToken);

    public async Task<int?> GetCounterValueAsync(string seriesKey, CancellationToken cancellationToken = default)
    {
        return await _context.InvoiceNumberCounters
            .Where(c => c.SeriesKey == seriesKey)
            .Select(c => (int?)c.LastValue)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task SetCounterValueAsync(string seriesKey, int lastValue, CancellationToken cancellationToken = default)
    {
        await _context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "InvoiceNumberCounters" ("SeriesKey", "LastValue") VALUES ({seriesKey}, {lastValue})
            ON CONFLICT ("SeriesKey") DO UPDATE SET "LastValue" = EXCLUDED."LastValue"
            """, cancellationToken);
    }

    public async Task<List<string>> GetInvoiceNumbersOfOrganizerAsync(Guid organizerId, CancellationToken cancellationToken = default)
    {
        return await _context.Invoices
            .Where(i => i.OrganizerId == organizerId)
            .Select(i => i.InvoiceNumber)
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> InvoiceNumberExistsAsync(Guid organizerId, string invoiceNumber, CancellationToken cancellationToken = default)
    {
        return await _context.Invoices
            .AnyAsync(i => i.OrganizerId == organizerId && i.InvoiceNumber == invoiceNumber, cancellationToken);
    }

    public Task<int> ReserveVariableSymbolSequenceAsync(int year, CancellationToken cancellationToken = default) =>
        ReserveAsync($"vs:{year}", async () =>
        {
            var symbols = await _context.Invoices
                .Where(i => i.VariableSymbol != null && i.VariableSymbol.Length == VariableSymbol.MaxLength)
                .Select(i => i.VariableSymbol)
                .ToListAsync(cancellationToken);

            return symbols
                .Select(vs => VariableSymbol.InvoiceSequenceOf(vs, year) ?? 0)
                .DefaultIfEmpty(0)
                .Max();
        }, minimum: 1, cancellationToken);

    public async Task<string?> FindActiveInvoiceNumberByVariableSymbolAsync(Guid organizerId, string variableSymbol,
        Guid? excludeInvoiceId, CancellationToken cancellationToken = default)
    {
        // Leading zeros do not tell symbols apart (B-016): "0123" and "123" are one payment reference for a bank.
        var significant = variableSymbol.TrimStart('0');
        return await _context.Invoices
            .Where(i => i.VariableSymbol != null
                        && i.VariableSymbol.TrimStart('0') == significant
                        && i.Status != InvoiceStatus.Cancelled
                        && i.OrganizerId == organizerId
                        && i.Id != excludeInvoiceId)
            .OrderBy(i => i.CreatedAt)
            .Select(i => i.InvoiceNumber)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>
    /// Increments the counter row of the series (to at least <paramref name="minimum"/>) and returns the new value. The
    /// UPDATE/INSERT … RETURNING statements are atomic in PostgreSQL, so concurrent requests are serialized on the counter
    /// row and every caller gets a value nobody else got. A missing row is created from the highest value already used by
    /// stored invoices (GREATEST keeps a concurrently created row consistent).
    /// </summary>
    private async Task<int> ReserveAsync(string seriesKey, Func<Task<int>> highestStoredValue, int minimum, CancellationToken cancellationToken)
    {
        var updated = await _context.Database
            .SqlQuery<int>($"""
                UPDATE "InvoiceNumberCounters" SET "LastValue" = GREATEST("LastValue" + 1, {minimum})
                WHERE "SeriesKey" = {seriesKey}
                RETURNING "LastValue" AS "Value"
                """)
            .ToListAsync(cancellationToken);
        if (updated.Count == 1)
        {
            return updated[0];
        }

        var next = Math.Max(await highestStoredValue() + 1, minimum);
        var inserted = await _context.Database
            .SqlQuery<int>($"""
                INSERT INTO "InvoiceNumberCounters" ("SeriesKey", "LastValue") VALUES ({seriesKey}, {next})
                ON CONFLICT ("SeriesKey") DO UPDATE
                SET "LastValue" = GREATEST("InvoiceNumberCounters"."LastValue" + 1, EXCLUDED."LastValue")
                RETURNING "LastValue" AS "Value"
                """)
            .ToListAsync(cancellationToken);
        return inserted.Single();
    }

    public async Task<bool> ExistsByApplicationIdAsync(Guid applicationId, CancellationToken cancellationToken = default)
    {
        return await _context.Invoices
            .AnyAsync(i => i.ApplicationId == applicationId, cancellationToken);
    }

    public async Task<Invoice?> GetActiveByApplicationIdAsync(Guid applicationId, CancellationToken cancellationToken = default)
    {
        return await _context.Invoices
            .Where(i => i.ApplicationId == applicationId && i.Status != Shared.Enums.InvoiceStatus.Cancelled)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<List<Invoice>> GetSentInvoicesBeforeDueDateAsync(DateTime dueDate, CancellationToken cancellationToken = default)
    {
        return await _context.Invoices
            // D-053: a partially paid invoice reached the parent (they paid a part), so it becomes overdue as well.
            .Where(i => (i.Status == Shared.Enums.InvoiceStatus.Sent || i.Status == Shared.Enums.InvoiceStatus.PartiallyPaid)
                        && i.DueDate < dueDate)
            // An invoice of an application the parent cancelled is not "overdue": it stays as it is until the organizer
            // records a late transfer or cancels the invoice.
            .Where(i => i.Application.Status != Shared.Enums.ApplicationStatus.Cancelled)
            // Nothing to pay, nothing overdue (D-052, B-146): a 0 Kč invoice, or any invoice of a free event (price 0 Kč,
            // FreeEvent.IsFree, written out for SQL), which can be neither sent nor reminded any more.
            .Where(i => i.Amount > 0m && i.Application.Camp.Price > 0m)
            .ToListAsync(cancellationToken);
    }

    public async Task<int> CountUnpaidByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default)
    {
        return await UnpaidOfOrganizer(organizerId).CountAsync(cancellationToken);
    }

    public async Task<(List<Invoice> Items, int TotalCount)> GetUnpaidByOrganizerIdAsync(
        Guid organizerId,
        Guid? campId,
        int page,
        int pageSize,
        string? sortBy,
        CancellationToken cancellationToken = default)
    {
        var query = UnpaidOfOrganizer(organizerId);
        if (campId.HasValue)
        {
            query = query.Where(i => i.Application.CampId == campId.Value);
        }

        var totalCount = await query.CountAsync(cancellationToken);

        // The id breaks ties, so the pages and the order the detail's Previous / Next follow are stable.
        var sort = ListSort.Parse(sortBy);
        IOrderedQueryable<Invoice> ordered = (sort.Key, sort.Descending) switch
        {
            ("duedate", true) => query.OrderByDescending(i => i.DueDate),
            ("camp", false) => query.OrderBy(i => i.Application.Camp.StartDate).ThenBy(i => i.Application.Camp.Name).ThenBy(i => i.DueDate),
            ("camp", true) => query.OrderByDescending(i => i.Application.Camp.StartDate).ThenByDescending(i => i.Application.Camp.Name).ThenBy(i => i.DueDate),
            _ => query.OrderBy(i => i.DueDate)
        };

        var items = await ordered
            .ThenBy(i => i.Id)
            .Include(i => i.Application)
                .ThenInclude(a => a.Camp)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    // What the parent still owes: the dashboard tile "Neuhrazené faktury" and the list across camps (B-032) count and
    // list exactly these invoices; a partially paid invoice is unpaid too (D-053). A new status the parent still pays is
    // one more line in the status condition below.
    private IQueryable<Invoice> UnpaidOfOrganizer(Guid organizerId) =>
        _context.Invoices
            .Where(i => i.Application.Camp.OrganizerId == organizerId &&
                        i.Application.Status != ApplicationStatus.Cancelled &&
                        // A 0 Kč invoice or an invoice of a free event is no debt (D-052, B-146), like the overdue job.
                        i.Amount > 0m && i.Application.Camp.Price > 0m &&
                        (i.Status == InvoiceStatus.Issued ||
                         i.Status == InvoiceStatus.Sent ||
                         i.Status == InvoiceStatus.PartiallyPaid ||
                         i.Status == InvoiceStatus.Overdue));

    public async Task<List<Invoice>> GetByApplicationIdsAsync(List<Guid> applicationIds, CancellationToken cancellationToken = default)
    {
        return await _context.Invoices
            .Where(i => applicationIds.Contains(i.ApplicationId))
            .OrderByDescending(i => i.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<(List<Invoice> Items, int TotalCount)> GetByCampIdAsync(Guid campId, string? status, bool? isPaid, bool overdueOnly, int page, int pageSize, string sortBy, CancellationToken cancellationToken = default)
    {
        var query = _context.Invoices
            .Include(i => i.Application)
            .Where(i => i.Application.CampId == campId);

        if (!string.IsNullOrEmpty(status) && Enum.TryParse<Shared.Enums.InvoiceStatus>(status, true, out var statusEnum))
        {
            query = query.Where(i => i.Status == statusEnum);
        }

        if (isPaid == true)
        {
            query = query.Where(i => i.Status == Shared.Enums.InvoiceStatus.Paid);
        }
        else if (isPaid == false)
        {
            query = query.Where(i => i.Status != Shared.Enums.InvoiceStatus.Paid);
        }

        if (overdueOnly)
        {
            query = query.Where(i => i.Status == Shared.Enums.InvoiceStatus.Overdue);
        }

        var totalCount = await query.CountAsync(cancellationToken);

        IOrderedQueryable<Invoice> ordered = sortBy?.ToLowerInvariant() switch
        {
            "invoicenumber" => query.OrderBy(i => i.InvoiceNumber),
            "amount" => query.OrderBy(i => i.Amount),
            "duedate" => query.OrderBy(i => i.DueDate),
            "status" => query.OrderBy(i => i.Status),
            "paidat" => query.OrderByDescending(i => i.PaidAt),
            _ => query.OrderByDescending(i => i.CreatedAt)
        };

        // The id breaks ties, so the pages of a list that is read page by page (the MCP tools) neither repeat nor skip a row.
        var items = await ordered
            .ThenBy(i => i.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public async Task<Invoice> AddAsync(Invoice invoice, CancellationToken cancellationToken = default)
    {
        await _context.Invoices.AddAsync(invoice, cancellationToken);
        return invoice;
    }

    public void Detach(Invoice invoice)
    {
        _context.Entry(invoice).State = EntityState.Detached;
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
                                           {
                                               SqlState: PostgresErrorCodes.UniqueViolation,
                                               ConstraintName: InvoiceNumberUniqueIndex,
                                           })
        {
            throw new InvoiceNumberTakenException(ex);
        }
    }

    /// <summary>Unique index organizer + invoice number (InvoiceConfiguration, D-054).</summary>
    private const string InvoiceNumberUniqueIndex = "IX_Invoices_OrganizerId_InvoiceNumber";
}
