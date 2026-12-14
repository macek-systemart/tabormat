using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// Settings of the numbering of invoices to parents (D-054): the organizer's template and next number, a camp's own
/// series and its event code. The numbers themselves are allocated only by <see cref="IInvoiceNumberAllocator"/>.
/// The organizer edits, the admin reads (D-050).
/// </summary>
public interface IInvoiceNumberingService
{
    Task<(InvoiceNumberingResponse? Response, string? Error, int StatusCode)> GetForOrganizerAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    Task<(InvoiceNumberingResponse? Response, string? Error, int StatusCode)> UpdateForOrganizerAsync(
        Guid organizerId, Guid userId, bool isAdmin, UpdateInvoiceNumberingRequest request, CancellationToken cancellationToken = default);

    /// <param name="year">Year of the issue date the next number is shown for; null = the current year in Prague.</param>
    Task<(CampInvoiceNumberingResponse? Response, string? Error, int StatusCode)> GetForCampAsync(
        Guid campId, Guid userId, bool isAdmin, int? year, CancellationToken cancellationToken = default);

    Task<(CampInvoiceNumberingResponse? Response, string? Error, int StatusCode)> UpdateForCampAsync(
        Guid campId, Guid userId, bool isAdmin, UpdateCampInvoiceNumberingRequest request, CancellationToken cancellationToken = default);
}
