using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

public interface IInvoiceGeneratorService
{
    Task<(GenerateInvoiceResponse? Response, string? Error, int StatusCode)> GenerateInvoiceAsync(
        Guid applicationId,
        DateTime? issueDate = null,
        DateTime? dueDate = null,
        CancellationToken cancellationToken = default);
}
