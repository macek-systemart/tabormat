using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The requests of a parent to correct the core of a sent application, and the organizer's decision about them (D-144). The parent cannot write the name, the date of birth, the birth number
/// or the health insurance company of the child after sending; he asks, the organizer approves (the values go to the application and the history, the parent gets an e-mail) or rejects.
/// </summary>
public interface IApplicationChangeRequestService
{
    Task<(ChangeRequestResponse? Response, string? Error, int StatusCode)> CreateAsync(
        Guid applicationId, Guid userId, bool isAdmin, CreateChangeRequestRequest request, CancellationToken cancellationToken = default);

    /// <summary>The requests of an application, newest first: the parent who owns it, the organizer of its event and the admin read them.</summary>
    Task<(List<ChangeRequestResponse>? Items, string? Error, int StatusCode)> ListByApplicationAsync(
        Guid applicationId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    /// <summary>The requests of one event (all, or one status), for the organizer of the event and the admin.</summary>
    Task<(PaginatedResponse<ChangeRequestResponse>? Response, string? Error, int StatusCode)> ListByCampAsync(
        Guid campId, Guid userId, bool isAdmin, ChangeRequestStatus? status, int page, int pageSize, CancellationToken cancellationToken = default);

    /// <summary>The waiting requests of all the events of one organizer, the longest waiting first (the tile on the dashboard).</summary>
    Task<(PaginatedResponse<ChangeRequestResponse>? Response, string? Error, int StatusCode)> ListPendingByOrganizerAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid? campId, int page, int pageSize, CancellationToken cancellationToken = default);

    Task<(ChangeRequestResponse? Response, string? Error, int StatusCode)> ApproveAsync(
        Guid requestId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    Task<(ChangeRequestResponse? Response, string? Error, int StatusCode)> RejectAsync(
        Guid requestId, Guid userId, bool isAdmin, RejectChangeRequestRequest request, CancellationToken cancellationToken = default);

    /// <summary>The parent takes back a request nobody has decided yet.</summary>
    Task<(ChangeRequestResponse? Response, string? Error, int StatusCode)> WithdrawAsync(
        Guid requestId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);
}
