using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>What a parent may change in a sent application and until when (D-143), and the deadline of an event.</summary>
public interface IApplicationEditService
{
    /// <summary>What the parent of the application may change now: the parent who owns it, the organizer of its event and the admin read it (a draft is read by the parent alone).</summary>
    Task<(ApplicationEditStateResponse? Response, string? Error, int StatusCode)> GetEditStateAsync(
        Guid applicationId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    /// <summary>The deadline of an event (the organizer of the event and the admin).</summary>
    Task<(ParentEditDeadlineResponse? Response, string? Error, int StatusCode)> GetDeadlineAsync(
        Guid campId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    /// <summary>Sets the deadline of an event, or restores the default (three days before the start) with a null day (the organizer of the event; the admin does not act for him).</summary>
    Task<(ParentEditDeadlineResponse? Response, string? Error, int StatusCode)> SetDeadlineAsync(
        Guid campId, Guid userId, bool isAdmin, UpdateParentEditDeadlineRequest request, CancellationToken cancellationToken = default);
}
