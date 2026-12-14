using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Tabormat.Infrastructure.Repositories;

public class PaymentRepository : IPaymentRepository
{
    private readonly TabormatDbContext _context;

    public PaymentRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public async Task<Payment?> GetByInvoiceIdAsync(Guid invoiceId, CancellationToken cancellationToken = default)
    {
        // An invoice can have several payments (paid, refunded, paid again): the paid one wins, then the newest.
        return await _context.Payments
            .Where(p => p.InvoiceId == invoiceId)
            .OrderByDescending(p => p.Status == Shared.Enums.PaymentStatus.Paid)
            .ThenByDescending(p => p.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<List<Payment>> GetAllByInvoiceIdAsync(Guid invoiceId, CancellationToken cancellationToken = default)
    {
        return await _context.Payments
            .Where(p => p.InvoiceId == invoiceId)
            .OrderBy(p => p.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<Payment>> GetByInvoiceIdsAsync(List<Guid> invoiceIds, CancellationToken cancellationToken = default)
    {
        return await _context.Payments
            .Where(p => invoiceIds.Contains(p.InvoiceId))
            .ToListAsync(cancellationToken);
    }

    public async Task<Payment> AddAsync(Payment payment, CancellationToken cancellationToken = default)
    {
        await _context.Payments.AddAsync(payment, cancellationToken);
        return payment;
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await _context.SaveChangesAsync(cancellationToken);
    }
}
