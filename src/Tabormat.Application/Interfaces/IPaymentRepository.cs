using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

public interface IPaymentRepository
{
    Task<Payment?> GetByInvoiceIdAsync(Guid invoiceId, CancellationToken cancellationToken = default);
    /// <summary>All payments of the invoice (paid and refunded), oldest first (D-053: an invoice takes several).</summary>
    Task<List<Payment>> GetAllByInvoiceIdAsync(Guid invoiceId, CancellationToken cancellationToken = default);
    Task<List<Payment>> GetByInvoiceIdsAsync(List<Guid> invoiceIds, CancellationToken cancellationToken = default);
    Task<Payment> AddAsync(Payment payment, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
