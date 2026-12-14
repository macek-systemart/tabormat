using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>Issuing invoices to parents: uploaded PDF, generated invoice (single and bulk), replacement.</summary>
public interface IInvoiceIssuingService
{
    Task<(UploadExternalInvoiceResponse? Response, string? Error, int StatusCode)> UploadExternalInvoiceAsync(
        Guid applicationId,
        Guid organizerUserId,
        string fileName,
        Stream fileStream,
        long fileSizeBytes,
        decimal amount,
        DateTime dueDate,
        string? variableSymbol,
        bool isAdmin,
        bool replace = false,
        CancellationToken cancellationToken = default);

    Task<(GenerateInvoiceResponse? Response, string? Error, int StatusCode)> GenerateInvoiceForApplicationAsync(
        Guid applicationId,
        Guid organizerUserId,
        bool isAdmin,
        DateTime? issueDate = null,
        DateTime? dueDate = null,
        bool replace = false,
        CancellationToken cancellationToken = default);

    Task<(BulkGenerateInvoiceResponse? Response, string? Error, int StatusCode)> GenerateBulkInvoicesAsync(
        Guid campId,
        Guid organizerUserId,
        bool isAdmin,
        BulkGenerateInvoiceRequest request,
        CancellationToken cancellationToken = default);
}
