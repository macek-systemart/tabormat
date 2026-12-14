using Tabormat.Application.Models;
using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The entry check of an event (D-141): the children whose applications are approved, with the payment, the documents, the paper originals and the extra columns of other parts of the
/// application (<see cref="ICheckInColumnSource"/>), as a table and as a printed list. For the organizer of the event and the admin (to read); the originals are recorded through
/// <see cref="IApplicationDocumentService.SetOriginalAsync"/>.
/// </summary>
public interface ICampCheckInService
{
    Task<(CampCheckInResponse? Response, string? Error, int StatusCode)> GetCheckInAsync(
        Guid campId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    /// <summary>The data of the printed list; the PDF itself is made by <see cref="IPdfGeneratorService.GenerateCheckInPdf"/>.</summary>
    Task<(CheckInPdfData? Data, string? Error, int StatusCode)> GetCheckInPdfDataAsync(
        Guid campId, Guid userId, bool isAdmin, CheckInPdfMode mode, CancellationToken cancellationToken = default);
}
