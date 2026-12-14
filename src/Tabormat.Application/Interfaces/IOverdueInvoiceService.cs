namespace Tabormat.Application.Interfaces;

public interface IOverdueInvoiceService
{
    Task<int> ProcessOverdueInvoicesAsync(CancellationToken cancellationToken = default);
}
