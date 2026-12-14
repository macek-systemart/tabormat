using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The transport and the handover of the child of an application (D-145, D-146): the options the parent chose, the note, the adults who may collect the child, the consent of a parent to a
/// departure without an adult and the request to collect the child earlier. The parent of the application and the organizer of its event read it; the admin does not
/// (<c>ResourceAccess.ForApplicationHandover</c>).
/// </summary>
public interface IApplicationLogisticsService
{
    Task<(ApplicationLogisticsResponse? Response, string? Error, int StatusCode)> GetAsync(
        Guid applicationId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves what the caller may write: the parent all of it (until the deadline of the event, D-143), the organizer only the choice of the options and the own transport of a sent application.
    /// </summary>
    Task<(ApplicationLogisticsResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid applicationId, Guid userId, bool isAdmin, UpdateApplicationLogisticsRequest request, CancellationToken cancellationToken = default);

    /// <summary>The parent asks to collect the child earlier on a day of the event; a request that stands is replaced (and has to be confirmed again).</summary>
    Task<(ApplicationLogisticsResponse? Response, string? Error, int StatusCode)> RequestEarlyPickupAsync(
        Guid applicationId, Guid userId, bool isAdmin, RequestEarlyPickupRequest request, CancellationToken cancellationToken = default);

    /// <summary>The parent takes the request back (a confirmed one too: the organizer reads it in the history).</summary>
    Task<(ApplicationLogisticsResponse? Response, string? Error, int StatusCode)> WithdrawEarlyPickupAsync(
        Guid applicationId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    /// <summary>The organizer of the event confirms the request with one click; the parent gets a fixed e-mail (D-146).</summary>
    Task<(ApplicationLogisticsResponse? Response, string? Error, int StatusCode)> ConfirmEarlyPickupAsync(
        Guid applicationId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);
}
